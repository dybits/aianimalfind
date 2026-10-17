using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>The same-origin photo address: only three headers of Main's answer are used, the body is capped and the status is a bare one.</summary>
public sealed class ListingPhotoProxyEndpointTests : IDisposable
{
    private static readonly Guid _listing = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _photo = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");

    private readonly Mock<IMainApiClient> _client = new();
    private readonly FakeLoggerProvider _logs = new();

    private static DefaultHttpContext NewContext()
    {
        var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        return new DefaultHttpContext { RequestServices = services, Response = { Body = new MemoryStream() } };
    }

    private static MainPhotoResult Ok(byte[] body, string? contentType = "image/jpeg", long? length = null, string? cache = "max-age=300, private") =>
        MainPhotoResult.Success(new HttpResponseMessage(System.Net.HttpStatusCode.OK), new MemoryStream(body), contentType, length ?? body.Length, cache);

    private async Task<DefaultHttpContext> RunAsync(MainPhotoResult answer, string size = "thumb")
    {
        _client.Setup(c => c.GetPhotoAsync(_listing, _photo, size, It.IsAny<CancellationToken>())).ReturnsAsync(answer);
        var context = NewContext();
        using var factory = LoggerFactory.Create(b => b.AddProvider(_logs));
        var result = await ListingPhotoProxyEndpoint.HandleAsync(_listing, _photo, size, context, _client.Object, factory);
        await result.ExecuteAsync(context);
        return context;
    }

    public void Dispose() => _logs.Dispose();

    private bool Logged(int eventId) => _logs.Collector.GetSnapshot().Any(r => r.Id.Id == eventId);

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S1")]
    public async Task Handle_Jpeg_IsStreamedWithOnlyTheAllowedHeaders()
    {
        var context = await RunAsync(Ok([1, 2, 3, 4]));

        var headers = context.Response.Headers;
        context.Response.StatusCode.ShouldBe(200);
        headers.CacheControl.ToString().ShouldBe("private, max-age=300");
        context.Response.ContentType.ShouldBe("image/jpeg");
        headers.ContentType.ToString().ShouldBe("image/jpeg");
        headers.ContentDisposition.ToString().ShouldBe("inline");
        headers.XContentTypeOptions.ToString().ShouldBe("nosniff");
        context.Response.ContentLength.ShouldBe(4);
        ((MemoryStream)context.Response.Body).ToArray().ShouldBe([1, 2, 3, 4]);
        headers.ContainsKey("Set-Cookie").ShouldBeFalse();
        headers.ContainsKey("ETag").ShouldBeFalse();
        headers.ContainsKey("Server").ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S1")]
    [InlineData("private, no-store")]
    [InlineData("public, max-age=300")]
    [InlineData("private, max-age=86400")]
    [InlineData("max-age=300")]
    [InlineData("whatever")]
    [InlineData(null)]
    public async Task Handle_AnyOtherCacheValue_BecomesPrivateNoStore(string? cache)
    {
        var context = await RunAsync(Ok([1], cache: cache));

        context.Response.Headers.CacheControl.ToString().ShouldBe("private, no-store");
    }

    [Theory]
    [InlineData("max-age=300, private", true)]
    [InlineData("private, max-age=300", true)]
    [InlineData("private, max-age=300, no-store", false)]
    [InlineData("public, private, max-age=300", false)]
    [InlineData("max-age=299, private", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsPublicCacheControl_AcceptsExactlyMainsCacheableValue(string? value, bool expected)
    {
        ListingPhotoProxyEndpoint.IsPublicCacheControl(value).ShouldBe(expected);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S3")]
    [InlineData("image/png")]
    [InlineData("text/html")]
    [InlineData("image/svg+xml")]
    [InlineData(null)]
    public async Task Handle_AnythingButJpeg_IsABadGatewayWithoutABody(string? contentType)
    {
        var context = await RunAsync(Ok([1, 2], contentType));

        context.Response.StatusCode.ShouldBe(502);
        ((MemoryStream)context.Response.Body).Length.ShouldBe(0);
        Logged(7403).ShouldBeTrue();
    }

    [Fact]
    public async Task Handle_AnnouncedLengthOverTheCap_IsABadGateway()
    {
        var context = await RunAsync(Ok([1], length: ListingPhotoProxyEndpoint.MaxBodyBytes + 1));

        context.Response.StatusCode.ShouldBe(502);
    }

    [Fact]
    public async Task Handle_BodyLongerThanTheCapWhateverItAnnounced_AbortsTheConnection()
    {
        var aborted = false;
        var big = new byte[(int)ListingPhotoProxyEndpoint.MaxBodyBytes + 10];
        _client.Setup(c => c.GetPhotoAsync(_listing, _photo, "full", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Ok(big, length: 10));
        var context = NewContext();
        context.Features.Set<IHttpRequestLifetimeFeature>(new AbortProbe(() => aborted = true));
        using var factory = LoggerFactory.Create(b => b.AddProvider(_logs));

        var result = await ListingPhotoProxyEndpoint.HandleAsync(_listing, _photo, "full", context, _client.Object, factory);
        await result.ExecuteAsync(context);

        aborted.ShouldBeTrue();
        ((MemoryStream)context.Response.Body).Length.ShouldBeLessThanOrEqualTo(ListingPhotoProxyEndpoint.MaxBodyBytes);
        Logged(7403).ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S3")]
    [InlineData(404, 404)]
    [InlineData(401, 404)]
    [InlineData(403, 404)]
    [InlineData(410, 404)]
    [InlineData(500, 502)]
    [InlineData(400, 502)]
    [InlineData(503, 502)]
    public async Task Handle_RefusedPhoto_IsABareStatus(int mainStatus, int expected)
    {
        var context = await RunAsync(MainPhotoResult.Failed(mainStatus));

        context.Response.StatusCode.ShouldBe(expected);
        ((MemoryStream)context.Response.Body).Length.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S3")]
    public async Task Handle_Throttled_PassesTheWaitOn()
    {
        var context = await RunAsync(MainPhotoResult.Failed(429, TimeSpan.FromSeconds(12.2)));

        context.Response.StatusCode.ShouldBe(429);
        context.Response.Headers.RetryAfter.ToString().ShouldBe("13");
    }

    [Fact]
    public async Task Handle_Throttled_WithoutAWait_HasNoRetryAfter()
    {
        var context = await RunAsync(MainPhotoResult.Failed(429));

        context.Response.StatusCode.ShouldBe(429);
        context.Response.Headers.ContainsKey("Retry-After").ShouldBeFalse();
    }

    [Fact]
    public async Task Handle_NoAnswer_IsABadGatewayAndIsLogged()
    {
        var context = await RunAsync(MainPhotoResult.NoAnswer(MainUnavailableReason.Timeout));

        context.Response.StatusCode.ShouldBe(502);
        Logged(7403).ShouldBeTrue();
    }

    [Fact]
    public async Task Handle_TurnsOffTheStatusCodePages()
    {
        var feature = new Mock<IStatusCodePagesFeature>();
        feature.SetupProperty(f => f.Enabled, true);
        _client.Setup(c => c.GetPhotoAsync(_listing, _photo, "thumb", It.IsAny<CancellationToken>())).ReturnsAsync(MainPhotoResult.Failed(404));
        var context = NewContext();
        context.Features.Set(feature.Object);
        using var factory = LoggerFactory.Create(_ => { });

        await ListingPhotoProxyEndpoint.HandleAsync(_listing, _photo, "thumb", context, _client.Object, factory);

        feature.Object.Enabled.ShouldBeFalse();
    }

    private sealed class StalledStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Handle_BodyThatStallsAfterTheHeaders_IsGivenUpAfterTheIdleTimeoutAndAborted()
    {
        var aborted = false;
        var answer = MainPhotoResult.Success(new HttpResponseMessage(System.Net.HttpStatusCode.OK), new StalledStream(), "image/jpeg", null, "max-age=300, private");
        _client.Setup(c => c.GetPhotoAsync(_listing, _photo, "full", It.IsAny<CancellationToken>())).ReturnsAsync(answer);
        var context = NewContext();
        context.Features.Set<IHttpRequestLifetimeFeature>(new AbortProbe(() => aborted = true));
        using var factory = LoggerFactory.Create(b => b.AddProvider(_logs));

        var result = await ListingPhotoProxyEndpoint.HandleCoreAsync(_listing, _photo, "full", context, _client.Object, factory, TimeSpan.FromMilliseconds(50));
        await result.ExecuteAsync(context);

        aborted.ShouldBeTrue();
        Logged(7403).ShouldBeTrue();
    }

    [Fact]
    public void StreamIdleTimeout_IsThirtySeconds()
    {
        ListingPhotoProxyEndpoint.StreamIdleTimeout.ShouldBe(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void PathOf_IsTheSameOriginAddress()
    {
        ListingPhotoProxyEndpoint.PathOf(_listing, _photo, "thumb")
            .ShouldBe("/listing-photos/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47/thumb");
    }

    [Fact]
    public void Route_AllowsOnlyThumbAndFull_AndTheEndpointIsAnonymousWithAReason()
    {
        ListingPhotoProxyEndpoint.Route.ShouldContain("regex(^(thumb|full)$)");
        var source = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Main", "ListingPhotoProxyEndpoint.cs"));
        source.ShouldContain(".AllowAnonymous() //");
    }

    private sealed class AbortProbe(Action onAbort) : IHttpRequestLifetimeFeature
    {
        public CancellationToken RequestAborted { get; set; }

        public void Abort() => onAbort();
    }
}
