using System.Reflection;
using Main.Application.Abstractions;
using Main.Application.Listings;
using Main.Application.Moderation;
using Main.Application.Observability;
using Main.Application.Reports;
using Main.Domain.Moderation;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Security;

/// <summary>
/// The report and moderation flows log ids, counts and codes only (design section 8, D10): the emails of the reporter, the moderator and
/// the author, the report comment and the moderator's reason never reach the log sink, not even through a failure message.
/// </summary>
public sealed class ModerationLogHygieneTests : IDisposable
{
    private const string ReporterEmail = "reporter.secret@example.com";
    private const string Comment = "COMMENT-MARKER about the listing";
    private const string Reason = "REASON-MARKER removed because";

    private static readonly Guid _reporter = Guid.Parse("bbbbbbbb-0000-0000-0000-00000000000b");

    private readonly ModerationFixture _fixture = new();
    private readonly TestMeterFactory _meters = new();

    public void Dispose()
    {
        _fixture.Dispose();
        _meters.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<List<FakeLogRecord>> RunReportFlowsAsync()
    {
        var records = new List<FakeLogRecord>();
        foreach (var failure in new Exception?[] { null, new InvalidOperationException($"insert failed for {ReporterEmail} near {Comment}") })
        {
            var logger = new FakeLogger<ReportListingHandler>();
            var listings = new Mock<IListingQueries>();
            listings.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(RowBuilder.Public());
            var reports = new Mock<IReportRepository>();
            reports.Setup(r => r.LockActiveListingAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            reports.Setup(r => r.GetActivityAsync(_reporter, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ReporterActivity(0, null));
            var unitOfWork = new Mock<IUnitOfWork>();
            unitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(_reporter, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
                .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) => await operation(token));
            unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(failure is null ? Task.CompletedTask : Task.FromException(failure));
            var handler = new ReportListingHandler(
                new ReportListingValidator(), listings.Object, reports.Object, Mock.Of<IAuthorDirectory>(), unitOfWork.Object, Mock.Of<ISequentialIdGenerator>(),
                new FakeTimeProvider(ListingBuilder.Now), Options.Create(new ListingsOptions()), new MainMetrics(_meters), logger);

            await handler.HandleAsync(new ReportListingCommand(_reporter, ReporterEmail, ListingBuilder.ListingId, ReportReason.Other, Comment), Ct);
            records.AddRange(logger.Collector.GetSnapshot());
        }

        return records;
    }

    private async Task<List<FakeLogRecord>> RunModerationFlowsAsync()
    {
        var listing = ModerationFixture.StoredListing();
        _fixture.WithStored(listing, [ModerationFixture.OpenReport()]).WithStaffView(listing);
        await _fixture.Remove().HandleAsync(ModerationFixture.Command(Reason), Ct);

        using var failing = new ModerationFixture();
        failing.WithStored(ModerationFixture.StoredListing(), [], saveFailure: new InvalidOperationException($"insert failed for {ModerationFixture.ModeratorEmail} near {Reason}"));
        await failing.Remove().HandleAsync(ModerationFixture.Command(Reason), Ct);

        return [.. _fixture.Logger.Collector.GetSnapshot(), .. failing.Logger.Collector.GetSnapshot()];
    }

    private static void AssertClean(IEnumerable<FakeLogRecord> records)
    {
        var all = records.ToList();
        all.ShouldNotBeEmpty();
        foreach (var record in all)
        {
            var text = record.Message + " " + string.Join(' ', record.StructuredState?.Select(pair => $"{pair.Key}={pair.Value}") ?? []);
            foreach (var secret in new[] { ReporterEmail, ModerationFixture.ModeratorEmail, ModerationFixture.AuthorEmail, "COMMENT-MARKER", "REASON-MARKER", "@" })
            {
                text.ShouldNotContain(secret, customMessage: $"event {record.Id.Id} leaked a personal value");
            }

            record.Exception.ShouldBeNull("exceptions are never passed to the logger (their messages can quote values)");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Logs")]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public async Task ReportFlows_NeverLogTheReporterEmailOrTheComment()
    {
        var records = await RunReportFlowsAsync();

        records.Select(record => record.Id.Id).ShouldBe([8601, 8602]);
        AssertClean(records);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Logs")]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task ModerationFlows_NeverLogTheModeratorOrAuthorEmailOrTheReason()
    {
        var records = await RunModerationFlowsAsync();

        records.Select(record => record.Id.Id).ShouldBe([8501, 8505]);
        AssertClean(records);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Logs")]
    public void TheModerationLogMethods_TakeIdsCountsAndCodesOnly_NoStringNamedLikePersonalData()
    {
        var methods = typeof(MainLog).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.GetCustomAttributes<Microsoft.Extensions.Logging.LoggerMessageAttribute>().Any(attribute => attribute.EventId is >= 8400))
            .ToList();

        methods.ShouldNotBeEmpty();
        foreach (var parameter in methods.SelectMany(method => method.GetParameters()))
        {
            var name = parameter.Name!.ToLowerInvariant();
            foreach (var forbidden in new[] { "email", "comment", "phone", "latitude", "longitude", "description", "message" })
            {
                name.ShouldNotContain(forbidden);
            }

            if (name.Contains("reason", StringComparison.Ordinal))
            {
                parameter.ParameterType.IsEnum.ShouldBeTrue("a reason is logged as a code, never as free text");
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Logs")]
    public void TheNewEventIds_AreTheDocumentedOnes()
    {
        var ids = typeof(MainLog).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .SelectMany(method => method.GetCustomAttributes<Microsoft.Extensions.Logging.LoggerMessageAttribute>())
            .Select(attribute => attribute.EventId)
            .ToList();

        ids.ShouldBeUnique();
        ids.ShouldContain(8402);
        ids.ShouldContain(8501);
        ids.ShouldContain(8502);
        ids.ShouldContain(8503);
        ids.ShouldContain(8504);
        ids.ShouldContain(8601);
    }
}
