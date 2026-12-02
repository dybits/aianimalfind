using Main.Application.Listings.Retention;
using Main.Application.Observability;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Retention;

/// <summary>The purge pass (FEAT-028, ADR-0039): caps, the time budget, one failure never stops the others, a second run is a no-op, logs carry ids and counts only.</summary>
public sealed class ListingPurgePassTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private readonly TestMeterFactory _meters = new();
    private readonly FakeLogger<ListingPurgePass> _logger = new();
    private readonly Mock<IListingPurgeStore> _store = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(_now);
    private readonly RetentionOptions _options = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _meters.Dispose();

    private ListingPurgePass Pass() => new(_store.Object, Options.Create(_options), _time, new MainMetrics(_meters), _logger);

    private static PurgeCandidate Candidate(int n, TimeSpan? age = null) =>
        new(new Guid($"00000000-0000-0000-0000-{n:D12}"), _now - (age ?? TimeSpan.FromMinutes(1)));

    private void WithQueue(params PurgeCandidate[] queue) =>
        _store.Setup(s => s.GetQueueAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(queue);

    private void WithHousekeeping(int pending = 0, DateTimeOffset? oldest = null, int pruned = 0)
    {
        _store.Setup(s => s.PruneCreationLedgerAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(pruned);
        _store.Setup(s => s.GetBacklogAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new PurgeBacklog(pending, oldest));
    }

    private void PurgeSucceeds() =>
        _store.Setup(s => s.PurgeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingPurgeResult(PurgeOutcome.Purged));

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public async Task Run_PurgesEveryQueuedListing_AndCountsThem()
    {
        WithQueue(Candidate(1), Candidate(2), Candidate(3));
        PurgeSucceeds();
        WithHousekeeping();
        using var counter = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.listings.purged");

        var result = await Pass().RunAsync(Ct);

        result.Purged.ShouldBe(3);
        result.Failed.ShouldBe(0);
        result.CutOff.ShouldBeFalse();
        _store.Verify(s => s.PurgeAsync(It.IsAny<Guid>(), _now, It.IsAny<CancellationToken>()), Times.Exactly(3));
        counter.GetMeasurementSnapshot().Sum(m => m.Value).ShouldBe(3);
        counter.GetMeasurementSnapshot().ShouldAllBe(m => (string)m.Tags["reason"]! == "author");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-5/S1")]
    public async Task Run_LabelsAListingThatWaitedMoreThanAWeekAsLegacy()
    {
        WithQueue(Candidate(1, TimeSpan.FromDays(30)));
        PurgeSucceeds();
        WithHousekeeping();
        using var counter = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.listings.purged");

        await Pass().RunAsync(Ct);

        counter.GetMeasurementSnapshot().Single().Tags["reason"].ShouldBe("legacy");
        _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8840).Message.ShouldContain("Legacy");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S4")]
    public async Task Run_EmptyQueue_IsANoOp_AndTheSecondRunToo()
    {
        WithQueue();
        WithHousekeeping();

        var first = await Pass().RunAsync(Ct);
        var second = await Pass().RunAsync(Ct);

        first.Purged.ShouldBe(0);
        second.Purged.ShouldBe(0);
        _store.Verify(s => s.PurgeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S4")]
    public async Task Run_ListingAlreadyGone_IsNotCountedAsPurged_AndRaisesNoError()
    {
        WithQueue(Candidate(1));
        _store.Setup(s => s.PurgeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingPurgeResult(PurgeOutcome.AlreadyGone));
        WithHousekeeping();

        var result = await Pass().RunAsync(Ct);

        result.Purged.ShouldBe(0);
        result.Failed.ShouldBe(0);
        _logger.Collector.GetSnapshot().ShouldNotContain(r => r.Id.Id == 8840);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S5")]
    public async Task Run_OneFailure_DoesNotStopTheOthers_IsLoggedByIdAndTypeOnly_AndCounted()
    {
        var bad = Candidate(2);
        WithQueue(Candidate(1), bad, Candidate(3));
        _store.Setup(s => s.PurgeAsync(It.Is<Guid>(id => id != bad.ListingId), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingPurgeResult(PurgeOutcome.Purged));
        _store.Setup(s => s.PurgeAsync(bad.ListingId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("Server=tcp:secret.database.windows.net;title=Lost cat in Antakalnis"));
        WithHousekeeping();
        using var failed = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.listings.purge_failed");

        var result = await Pass().RunAsync(Ct);

        result.Purged.ShouldBe(2);
        result.Failed.ShouldBe(1);
        failed.GetMeasurementSnapshot().Sum(m => m.Value).ShouldBe(1);
        var record = _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8841);
        record.Message.ShouldBe($"Purging listing {bad.ListingId} failed (TimeoutException).");
        record.Exception.ShouldBeNull();
        _logger.Collector.GetSnapshot().ShouldAllBe(r => !r.Message.Contains("secret", StringComparison.Ordinal) && !r.Message.Contains("Antakalnis", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Performance")]
    public async Task Run_AsksForNoMoreThanTheCap_AndReportsCutOffWhenTheCapIsFull()
    {
        _options.MaxPurgesPerPass = 2;
        _store.Setup(s => s.GetQueueAsync(2, It.IsAny<CancellationToken>())).ReturnsAsync([Candidate(1), Candidate(2)]);
        PurgeSucceeds();
        WithHousekeeping(pending: 5, oldest: _now.AddHours(-2));

        var result = await Pass().RunAsync(Ct);

        result.Purged.ShouldBe(2);
        result.CutOff.ShouldBeTrue("more may wait: the next pass or signal takes them");
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Performance")]
    public async Task Run_StopsBeforeTheNextListingWhenTheTimeBudgetIsUsedUp_AndLogsIt()
    {
        _options.MaxPassDuration = TimeSpan.FromSeconds(10);
        WithQueue(Candidate(1), Candidate(2), Candidate(3));
        _store.Setup(s => s.PurgeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _time.Advance(TimeSpan.FromSeconds(6));
                return Task.FromResult(new ListingPurgeResult(PurgeOutcome.Purged));
            });
        WithHousekeeping();

        var result = await Pass().RunAsync(Ct);

        result.Purged.ShouldBe(2);
        result.CutOff.ShouldBeTrue();
        _logger.Collector.GetSnapshot().ShouldContain(r => r.Id.Id == 8847 && r.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Quota")]
    public async Task Run_PrunesTheCreationLedgerOlderThanTheKeepTime_AndLogsTheCount()
    {
        WithQueue();
        _store.Setup(s => s.GetBacklogAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new PurgeBacklog(0, null));
        _store.Setup(s => s.PruneCreationLedgerAsync(_now - TimeSpan.FromHours(48), It.IsAny<CancellationToken>())).ReturnsAsync(7);

        var result = await Pass().RunAsync(Ct);

        result.LedgerPruned.ShouldBe(7);
        _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8849).Message.ShouldBe("7 creation ledger rows pruned.");
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Observability")]
    public async Task Run_SetsTheBacklogGauges_FromTheOldestDeletion()
    {
        WithQueue();
        WithHousekeeping(pending: 4, oldest: _now.AddHours(-3));
        using var pending = new MetricCollector<int>(_meters, MainMetrics.MeterName, "main.listings.purge_pending");
        using var age = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.listings.purge_oldest_age");

        await Pass().RunAsync(Ct);
        pending.RecordObservableInstruments();
        age.RecordObservableInstruments();

        pending.GetMeasurementSnapshot()[^1].Value.ShouldBe(4);
        age.GetMeasurementSnapshot()[^1].Value.ShouldBe(3 * 3600);
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Observability")]
    public async Task Run_HousekeepingFailure_IsLoggedByTypeOnly_AndDoesNotFailThePass()
    {
        WithQueue(Candidate(1));
        PurgeSucceeds();
        _store.Setup(s => s.PruneCreationLedgerAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("secret"));
        _store.Setup(s => s.GetBacklogAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("secret"));

        var result = await Pass().RunAsync(Ct);

        result.Purged.ShouldBe(1);
        _logger.Collector.GetSnapshot().Where(r => r.Id.Id == 8401).ShouldAllBe(r => !r.Message.Contains("secret", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S4")]
    public async Task Run_OrphanReportsScrubbed_AreLoggedAsACountOnly()
    {
        WithQueue(Candidate(1));
        _store.Setup(s => s.PurgeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingPurgeResult(PurgeOutcome.Purged, 2));
        WithHousekeeping();

        await Pass().RunAsync(Ct);

        _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8848).Message.ShouldBe("2 orphan reports scrubbed of their comments.");
    }

    [Fact]
    public async Task Run_Cancelled_Throws_AndStopsBeforeThePurge()
    {
        WithQueue(Candidate(1));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => Pass().RunAsync(cancelled.Token));

        _store.Verify(s => s.PurgeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
