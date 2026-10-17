using System.Data.Common;
using System.Text.Json;
using Main.Api.Features.Listings;
using Main.Api.Hosting;
using Main.Application.Listings;
using Main.Application.Photos;
using Main.Application.Results;
using Main.Infrastructure.Imaging;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;

namespace Main.UnitTests.Security;

/// <summary>The fixes of the security pre-merge review (SEC-F5A-01, -03, -05).</summary>
public sealed class SecurityFixTests
{
    // ---- SEC-F5A-01 (c): the decode gate gives up waiting ----

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public async Task Gate_NoSlotWithinTheWaitTimeout_ThrowsBusyAndHoldsNothing()
    {
        using var gate = new ImageProcessingGate(1, TimeSpan.FromMilliseconds(50));
        using var held = await gate.EnterAsync(TestContext.Current.CancellationToken);

        await Should.ThrowAsync<ImageProcessingBusyException>(() => gate.EnterAsync(TestContext.Current.CancellationToken));

        held.Dispose();
        gate.Available.ShouldBe(1);
        using var again = await gate.EnterAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Gate_DefaultWaitIsFifteenSecondsAndAZeroWaitIsRefused()
    {
        ImageProcessingGate.DefaultWaitTimeout.ShouldBe(TimeSpan.FromSeconds(15));
        Should.Throw<ArgumentOutOfRangeException>(() => new ImageProcessingGate(1, TimeSpan.Zero));
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public async Task Processor_WhenTheGateStaysBusy_ThrowsBusyInsteadOfWaitingForever()
    {
        using var gate = new ImageProcessingGate(1, TimeSpan.FromMilliseconds(50));
        using var held = await gate.EnterAsync(TestContext.Current.CancellationToken);
        var processor = new SkiaImageProcessor(Options.Create(new ListingsOptions()), gate);
        using var file = new MemoryStream(ImageFixtures.Jpeg());

        await Should.ThrowAsync<ImageProcessingBusyException>(() => processor.ProcessAsync(file, TestContext.Current.CancellationToken));
    }

    // ---- SEC-F5A-01 (b): the header check needs no slot and decodes nothing ----

    private static SkiaImageProcessor Processor(ImageProcessingGate gate) => new(Options.Create(new ListingsOptions()), gate);

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public async Task Check_NeedsNoSlot_AndAcceptsAGoodFile()
    {
        using var gate = new ImageProcessingGate(1, TimeSpan.FromMilliseconds(50));
        using var held = await gate.EnterAsync(TestContext.Current.CancellationToken);
        using var file = new MemoryStream(ImageFixtures.Jpeg());

        (await Processor(gate).CheckAsync(file, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData("gif", PhotoErrorCodes.UnsupportedType)]
    [InlineData("exe", PhotoErrorCodes.InvalidImage)]
    [InlineData("truncated", PhotoErrorCodes.InvalidImage)]
    [InlineData("huge", PhotoErrorCodes.TooLarge)]
    public async Task Check_BadFiles_AreRejectedWithTheSameCodesAsProcessing(string kind, string code)
    {
        using var gate = new ImageProcessingGate();
        var bytes = kind switch
        {
            "gif" => ImageFixtures.Gif(),
            "exe" => ImageFixtures.Executable(),
            "truncated" => ImageFixtures.Jpeg()[..10],
            _ => ImageFixtures.Jpeg(),
        };
        var processor = kind == "huge"
            ? new SkiaImageProcessor(Options.Create(new ListingsOptions { MaxPhotoBytes = 100 * 1024 }), gate)
            : Processor(gate);
        using var file = new MemoryStream(kind == "huge" ? new byte[100 * 1024 + 1] : bytes);

        var rejected = await processor.CheckAsync(file, TestContext.Current.CancellationToken);

        rejected.ShouldNotBeNull().Code.ShouldBe(code);
    }

    [Fact]
    public void Check_NullStream_Throws()
    {
        using var gate = new ImageProcessingGate();
        Should.Throw<ArgumentNullException>(() => Processor(gate).CheckAsync(null!, TestContext.Current.CancellationToken));
    }

    // ---- SEC-F5A-01 (d): progressive JPEG ----

    private static byte[] JpegWithFrame(byte frameMarker) =>
    [
        0xFF, 0xD8,
        0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00,
        0xFF, 0xFF,
        0xFF, frameMarker, 0x00, 0x0B, 0x08, 0x00, 0x10, 0x00, 0x10, 0x01, 0x01, 0x11, 0x00,
        0xFF, 0xDA, 0x00, 0x02,
    ];

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData((byte)0xC2, true)]
    [InlineData((byte)0xC6, true)]
    [InlineData((byte)0xC0, false)]
    [InlineData((byte)0xC1, false)]
    public void IsProgressiveJpeg_ReadsTheFrameMarker(byte marker, bool progressive)
    {
        SkiaImageProcessor.IsProgressiveJpeg(JpegWithFrame(marker)).ShouldBe(progressive);
    }

    [Fact]
    public void IsProgressiveJpeg_FailsClosed_WhenTheWalkCannotCleanlyReachABaselineFrame()
    {
        // A scan or the end of the image before any frame header, junk between segments, a cut-off file and a nonsense length: all progressive.
        SkiaImageProcessor.IsProgressiveJpeg([0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x02, 0xFF, 0xC2]).ShouldBeTrue();
        SkiaImageProcessor.IsProgressiveJpeg([0xFF, 0xD8, 0xFF, 0xD9, 0x00, 0x00, 0x00, 0x00]).ShouldBeTrue();
        SkiaImageProcessor.IsProgressiveJpeg([0xFF, 0xD8, 0x12, 0x34, 0x56, 0x78]).ShouldBeTrue();
        SkiaImageProcessor.IsProgressiveJpeg([0xFF, 0xD8]).ShouldBeTrue();
        SkiaImageProcessor.IsProgressiveJpeg([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00]).ShouldBeTrue();
        SkiaImageProcessor.IsProgressiveJpeg([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x00, 0x00, 0x00, 0xFF, 0xC0]).ShouldBeTrue();
        // Markers without a length and fill bytes are skipped on the way to the frame.
        SkiaImageProcessor.IsProgressiveJpeg([0xFF, 0xD8, 0xFF, 0xD0, 0xFF, 0x01, 0xFF, 0xC2, 0x00, 0x0B, 0x08]).ShouldBeTrue();
        SkiaImageProcessor.IsProgressiveJpeg([0xFF, 0xD8, 0xFF, 0xD0, 0xFF, 0x01, 0xFF, 0xC0, 0x00, 0x0B, 0x08]).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void IsProgressiveJpeg_AJunkByteBeforeTheProgressiveFrame_IsStillProgressive()
    {
        var clean = JpegWithFrame(0xC2);
        // One stray byte between the APP0 segment and the frame header: libjpeg skips it, so the file still decodes as progressive.
        byte[] junk = [.. clean[..8], 0x00, .. clean[8..]];

        SkiaImageProcessor.IsProgressiveJpeg(clean).ShouldBeTrue();
        SkiaImageProcessor.IsProgressiveJpeg(junk).ShouldBeTrue();
        // The same junk before a baseline frame also ends the walk, and the lower limit applies: the safe side.
        SkiaImageProcessor.IsProgressiveJpeg([.. JpegWithFrame(0xC0)[..8], 0x00, .. JpegWithFrame(0xC0)[8..]]).ShouldBeTrue();
    }

    [Fact]
    public void ProgressiveLimits_AreTheDocumentedOnes()
    {
        SkiaImageProcessor.MaxProgressivePixels.ShouldBe(24_000_000);
        SkiaImageProcessor.MaxProgressivePixels.ShouldBeLessThan(SkiaImageProcessor.MaxScalablePixels);
    }

    // ---- SEC-F5A-01 (a): the upload rate limit ----

    private static readonly RateLimitingOptions _limits = new();

    private static DefaultHttpContext ContextFor(string subject)
    {
        var context = new DefaultHttpContext();
        context.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim("sub", subject)], "test"));
        return context;
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-9")]
    public void Upload_IsTenAnHourPerCallerAndPartitionedBySubject()
    {
        (_limits.Upload.PermitLimit, _limits.Upload.Window).ShouldBe((10, TimeSpan.FromHours(1)));
        RateLimitPolicies.CreateUpload(ContextFor("user-a"), _limits).PartitionKey.ShouldBe("sub:user-a");
        RateLimitPolicies.CreateUpload(ContextFor("user-b"), _limits).PartitionKey.ShouldBe("sub:user-b");
        RateLimitPolicies.RuleFor(RateLimitPolicies.Upload, _limits).ShouldBeSameAs(_limits.Upload);
    }

    [Fact]
    public void Upload_RuleIsValidated_AndTheShippedSettingsCarryIt()
    {
        var broken = new RateLimitingOptions { Upload = new RateLimitRule { PermitLimit = 0, Window = TimeSpan.FromHours(1), Segments = 6 } };

        new RateLimitingOptionsValidator().Validate(null, broken).Failures!.ShouldHaveSingleItem().ShouldContain("RateLimiting:Upload:PermitLimit");

        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(SourceTree.MainApi, "appsettings.json")));
        var upload = document.RootElement.GetProperty("RateLimiting").GetProperty("Upload");
        upload.GetProperty("PermitLimit").GetInt32().ShouldBe(10);
        upload.GetProperty("Window").GetString().ShouldBe("01:00:00");
    }

    // ---- SEC-F5A-03: database failures on any path ----

    private static async Task<(DefaultHttpContext Context, bool Handled, FakeLoggerProvider Logs)> HandleAsync(Exception exception)
    {
        var logs = new FakeLoggerProvider();
        await using var provider = ApiServices.Build(services => services.AddLogging(builder => builder.AddProvider(logs)));
        var context = ApiServices.Context(provider, "trace-db");
        var handler = new DataAccessExceptionHandler(
            provider.GetRequiredService<IProblemDetailsService>(),
            provider.GetRequiredService<ILogger<DataAccessExceptionHandler>>());

        var handled = await handler.TryHandleAsync(context, exception, TestContext.Current.CancellationToken);
        return (context, handled, logs);
    }

    private sealed class FakeDbException(string message) : DbException(message);

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Errors")]
    [InlineData("db")]
    [InlineData("update")]
    [InlineData("timeout")]
    public async Task DataAccessHandler_DatabaseFailure_Is503ProblemWithRetryAfterAndTheTypeOnlyInTheLog(string kind)
    {
        const string secret = "Server=tcp:sql-secret.database.windows.net; user anna@example.com";
        Exception exception = kind switch
        {
            "db" => new FakeDbException(secret),
            "update" => new DbUpdateException(secret),
            _ => new TimeoutException(secret),
        };

        var (context, handled, logs) = await HandleAsync(exception);

        handled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(503);
        context.Response.Headers.RetryAfter.ToString().ShouldBe("30");
        using var body = (await ApiServices.BodyAsync(context)).ShouldNotBeNull();
        body.RootElement.GetProperty("status").GetInt32().ShouldBe(503);
        body.RootElement.GetProperty("type").GetString().ShouldBe(MainProblems.TypeOf(ResultCodes.DatabaseUnavailable));
        body.RootElement.GetRawText().ShouldNotContain("sql-secret");
        var record = logs.Collector.GetSnapshot().Single(r => r.Id.Id == 8401);
        record.Exception.ShouldBeNull();
        record.Message.ShouldContain(exception.GetType().Name);
        record.Message.ShouldNotContain("sql-secret");
        record.Message.ShouldNotContain("anna@example.com");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Errors")]
    public async Task DataAccessHandler_AWrappedDatabaseFailure_IsRecognisedAndLogsTheOuterTypeOnly()
    {
        var (context, handled, logs) = await HandleAsync(new InvalidOperationException("wrapper Server=sql-secret", new FakeDbException("inner sql-secret")));

        handled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(503);
        var record = logs.Collector.GetSnapshot().Single(r => r.Id.Id == 8401);
        record.Message.ShouldContain("InvalidOperationException");
        record.Message.ShouldNotContain("sql-secret");
        DataAccessExceptionHandler.IsDataAccessFailure(new InvalidOperationException("x", new InvalidOperationException("y"))).ShouldBeFalse();
    }

    [Fact]
    public async Task DataAccessHandler_AnyOtherException_IsLeftToTheDefaultHandling()
    {
        var (context, handled, logs) = await HandleAsync(new InvalidOperationException("a bug"));

        handled.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(200);
        logs.Collector.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    public async Task DataAccessHandler_NullArguments_Throw()
    {
        await using var provider = ApiServices.Build();
        var handler = new DataAccessExceptionHandler(
            provider.GetRequiredService<IProblemDetailsService>(),
            provider.GetRequiredService<ILogger<DataAccessExceptionHandler>>());

        await Should.ThrowAsync<ArgumentNullException>(async () => await handler.TryHandleAsync(null!, new TimeoutException(), TestContext.Current.CancellationToken));
        await Should.ThrowAsync<ArgumentNullException>(async () => await handler.TryHandleAsync(new DefaultHttpContext(), null!, TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Errors")]
    public void ProblemDetailsSetup_RegistersTheHandler_AndSilencesTheDefaultLogForDatabaseFailuresOnly()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMainProblemDetails();
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<ExceptionHandlerOptions>>().Value;

        provider.GetServices<IExceptionHandler>().Select(h => h.GetType()).ShouldContain(typeof(DataAccessExceptionHandler));
        var callback = options.SuppressDiagnosticsCallback.ShouldNotBeNull();
        callback(new ExceptionHandlerSuppressDiagnosticsContext { HttpContext = new DefaultHttpContext(), Exception = new TimeoutException(), ExceptionHandledBy = default }).ShouldBeTrue();
        callback(new ExceptionHandlerSuppressDiagnosticsContext { HttpContext = new DefaultHttpContext(), Exception = new InvalidOperationException(), ExceptionHandledBy = default }).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Errors")]
    public void Settings_SilenceTheEntityFrameworkQueryErrorLog()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(SourceTree.MainApi, "appsettings.json")));
        var levels = document.RootElement.GetProperty("Logging").GetProperty("LogLevel");

        levels.GetProperty("Microsoft.EntityFrameworkCore.Query").GetString().ShouldBe("None");
        levels.GetProperty("Microsoft.EntityFrameworkCore.Database.Command").GetString().ShouldBe("None");
    }

    // ---- SEC-F5A-05: a limit per multipart section ----

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public void SectionLimit_IsAPhotoPlusSlack_NeverTheWholeRequest()
    {
        var limits = new ListingsOptions();

        CreateListingEndpoint.SectionLimit(limits).ShouldBe((5L + 2) * 1024 * 1024);
        CreateListingEndpoint.SectionLimit(limits).ShouldBeLessThan(limits.MaxRequestBytes);
        CreateListingEndpoint.SectionLimit(new ListingsOptions { MaxPhotoBytes = 5L * 1024 * 1024, MaxRequestBytes = 6L * 1024 * 1024 }).ShouldBe(6L * 1024 * 1024);
    }
}
