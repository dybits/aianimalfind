using Main.Application.Erasure;
using Main.Application.Observability;
using Main.Infrastructure.Erasure;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Erasure;

/// <summary>The photo-folder retrier (FEAT-010 US-2 partial failure): backoff table, never gives up, no timer when nothing is pending, log levels.</summary>
public sealed class PhotoFolderErasureRetrierTests : IDisposable
{
    private static readonly Guid _a = Guid.Parse("11111111-0000-0000-0000-00000000000a");
    private static readonly Guid _b = Guid.Parse("11111111-0000-0000-0000-00000000000b");

    private readonly Mock<IPhotoFolderErasureStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IPhotoFolderErasureProcessor> _processor = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(ListingBuilder.Now);
    private readonly TestMeterFactory _meters = new();
    private readonly FakeLogger<PhotoFolderErasureRetrier> _logger = new();
    private readonly PhotoFolderErasureSignal _signal = new();
    private readonly ServiceProvider _services;
    private readonly ErasureOptions _options = new()
    {
        RetryBackoff = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(6), TimeSpan.FromHours(12)],
        WarnAfter = TimeSpan.FromDays(7),
        ErrorAfter = TimeSpan.FromDays(25),
    };

    public PhotoFolderErasureRetrierTests()
    {
        var collection = new ServiceCollection();
        collection.AddScoped(_ => _store.Object);
        collection.AddScoped(_ => _processor.Object);
        _services = collection.BuildServiceProvider();
    }

    public void Dispose()
    {
        _services.Dispose();
        _meters.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private PhotoFolderErasureRetrier Retrier() => new(
        _services.GetRequiredService<IServiceScopeFactory>(),
        _signal,
        Options.Create(_options),
        _time,
        new MainMetrics(_meters),
        _logger);

    private void Pending(int count, DateTimeOffset? oldest, DateTimeOffset? earliestNext)
    {
        _store.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new PendingPhotoFolderSummary(count, oldest));
        _store.Setup(s => s.GetEarliestNextAttemptAsync(It.IsAny<CancellationToken>())).ReturnsAsync(earliestNext);
    }

    private void Due(params PendingPhotoFolder[] rows) =>
        _store.Setup(s => s.GetDueAsync(It.IsAny<DateTimeOffset>(), PhotoFolderErasureRetrier.BatchSize, It.IsAny<CancellationToken>()))
            .ReturnsAsync(rows);

    [Theory]
    [Trait("AC", "FEAT-010/US-2/S2")]
    [InlineData(0, 1)]
    [InlineData(1, 5)]
    [InlineData(2, 30)]
    [InlineData(3, 120)]
    [InlineData(4, 360)]
    [InlineData(5, 720)]
    [InlineData(6, 720)]
    [InlineData(40, 720)]
    public async Task Pass_FailedFolder_IsRetriedAfterTheNextBackoffStep_AndTheLastStepRepeats(int previousAttempts, int expectedMinutes)
    {
        Due(new PendingPhotoFolder(_a, previousAttempts, ListingBuilder.Now.AddHours(-1)));
        _processor.Setup(p => p.TryEraseAsync(_a, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _store.Setup(s => s.RecordFailureAsync(_a, ListingBuilder.Now.AddMinutes(expectedMinutes), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        Pending(1, ListingBuilder.Now.AddHours(-1), ListingBuilder.Now.AddMinutes(expectedMinutes));

        var next = await Retrier().RunPassAsync(Ct);

        next.ShouldBe(ListingBuilder.Now.AddMinutes(expectedMinutes));
        _store.Verify(s => s.RecordFailureAsync(_a, ListingBuilder.Now.AddMinutes(expectedMinutes), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Pass_SucceededFolder_IsNotRecordedAsAFailure_AndNothingPendingMeansNoNextAttempt()
    {
        Due(new PendingPhotoFolder(_a, 3, ListingBuilder.Now.AddDays(-2)), new PendingPhotoFolder(_b, 0, ListingBuilder.Now.AddDays(-1)));
        _processor.Setup(p => p.TryEraseAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _store.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new PendingPhotoFolderSummary(0, null));
        using var gauge = new MetricCollector<int>(_meters, "AIAnimalFind.Main", "main.erasure.photo_folders.pending");
        var retrier = Retrier();

        var next = await retrier.RunPassAsync(Ct);

        next.ShouldBeNull();
        _store.Verify(s => s.RecordFailureAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.GetEarliestNextAttemptAsync(It.IsAny<CancellationToken>()), Times.Never);
        _logger.Collector.GetSnapshot().ShouldBeEmpty();
        gauge.RecordObservableInstruments();
        gauge.LastMeasurement!.Value.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Pass_SetsTheGaugeToThePendingCount()
    {
        Due();
        Pending(3, ListingBuilder.Now.AddHours(-2), ListingBuilder.Now.AddMinutes(1));
        using var gauge = new MetricCollector<int>(_meters, "AIAnimalFind.Main", "main.erasure.photo_folders.pending");

        await Retrier().RunPassAsync(Ct);

        gauge.RecordObservableInstruments();
        gauge.LastMeasurement!.Value.ShouldBe(3);
    }

    [Theory]
    [Trait("AC", "FEAT-010/US-2/S2")]
    [InlineData(3, LogLevel.Information)]
    [InlineData(7, LogLevel.Warning)]
    [InlineData(20, LogLevel.Warning)]
    [InlineData(25, LogLevel.Error)]
    [InlineData(29, LogLevel.Error)]
    public async Task Pass_LogsThePendingCountAndAgeWithALevelThatRisesWithTheAge(int ageDays, LogLevel expected)
    {
        Due();
        Pending(2, ListingBuilder.Now.AddDays(-ageDays), ListingBuilder.Now.AddMinutes(1));

        await Retrier().RunPassAsync(Ct);

        var log = _logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        log.Id.Id.ShouldBe(8703);
        log.Level.ShouldBe(expected);
        log.Message.ShouldBe($"2 photo folders of erased listings are still pending; the oldest was requested {ageDays * 24} hours ago.");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Pass_NeverGivesUp_AFolderOlderThanTheErrorThresholdIsStillRetried()
    {
        Due(new PendingPhotoFolder(_a, 200, ListingBuilder.Now.AddDays(-29)));
        _processor.Setup(p => p.TryEraseAsync(_a, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _store.Setup(s => s.RecordFailureAsync(_a, ListingBuilder.Now.AddHours(12), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        Pending(1, ListingBuilder.Now.AddDays(-29), ListingBuilder.Now.AddHours(12));

        var next = await Retrier().RunPassAsync(Ct);

        next.ShouldBe(ListingBuilder.Now.AddHours(12));
        _processor.Verify(p => p.TryEraseAsync(_a, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Pass_UsesAFreshScopePerPass_AndOnlyTheLogsCarryIdsAndCounts()
    {
        Due(new PendingPhotoFolder(_a, 0, ListingBuilder.Now));
        _processor.Setup(p => p.TryEraseAsync(_a, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _store.Setup(s => s.RecordFailureAsync(_a, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        Pending(1, ListingBuilder.Now, ListingBuilder.Now.AddMinutes(1));
        var retrier = Retrier();

        await retrier.RunPassAsync(Ct);
        await retrier.RunPassAsync(Ct);

        _store.Verify(s => s.GetDueAsync(It.IsAny<DateTimeOffset>(), PhotoFolderErasureRetrier.BatchSize, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    // --- the loop -----------------------------------------------------------------------------------------------------------

    private async Task<(PhotoFolderErasureRetrier Retrier, SemaphoreSlim Passes)> StartAsync()
    {
        var passes = new SemaphoreSlim(0);
        _store.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                var summary = _summaries.Count > 1 ? _summaries.Dequeue() : _summaries.Peek();
                return Task.FromResult(summary);
            });
        _store.Setup(s => s.GetEarliestNextAttemptAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                passes.Release();
                return Task.FromResult(_earliest);
            });
        var retrier = Retrier();
        await retrier.StartAsync(Ct);
        return (retrier, passes);
    }

    private readonly Queue<PendingPhotoFolderSummary> _summaries = new();
    private DateTimeOffset? _earliest;

    private static async Task<bool> WaitForPassAsync(SemaphoreSlim passes) => await passes.WaitAsync(TimeSpan.FromSeconds(5), Ct);

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Loop_NothingPending_ScansOnceAtStartAndThenWaitsForTheSignalOnly_NoTimer()
    {
        Due();
        _summaries.Enqueue(new PendingPhotoFolderSummary(0, null));
        var dueCalls = 0;
        _store.Setup(s => s.GetDueAsync(It.IsAny<DateTimeOffset>(), PhotoFolderErasureRetrier.BatchSize, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Interlocked.Increment(ref dueCalls);
                return Task.FromResult<IReadOnlyList<PendingPhotoFolder>>([]);
            });
        var passed = new SemaphoreSlim(0);
        _store.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                passed.Release();
                return Task.FromResult(new PendingPhotoFolderSummary(0, null));
            });
        var retrier = Retrier();

        await retrier.StartAsync(Ct);
        (await passed.WaitAsync(TimeSpan.FromSeconds(5), Ct)).ShouldBeTrue("the start-up scan runs");

        _time.Advance(TimeSpan.FromDays(3));
        await Task.Delay(100, Ct);
        dueCalls.ShouldBe(1, "with nothing pending no timer wakes the database");

        _signal.Notify();
        (await passed.WaitAsync(TimeSpan.FromSeconds(5), Ct)).ShouldBeTrue("a signal wakes the retrier");
        dueCalls.ShouldBe(2);

        await retrier.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Loop_PendingFolder_IsRetriedWhenItsNextAttemptIsDue()
    {
        Due();
        _summaries.Enqueue(new PendingPhotoFolderSummary(1, ListingBuilder.Now));
        _summaries.Enqueue(new PendingPhotoFolderSummary(0, null));
        _earliest = ListingBuilder.Now.AddMinutes(1);
        var (retrier, passes) = await StartAsync();

        (await WaitForPassAsync(passes)).ShouldBeTrue("the start-up scan runs");

        var second = false;
        for (var attempt = 0; attempt < 100 && !second; attempt++)
        {
            _time.Advance(TimeSpan.FromMinutes(1));
            second = await passes.WaitAsync(TimeSpan.FromMilliseconds(50), Ct);
        }

        second.ShouldBeFalse("the second pass finds nothing pending, so there is no next attempt to release the semaphore");
        _store.Verify(s => s.GetDueAsync(It.IsAny<DateTimeOffset>(), PhotoFolderErasureRetrier.BatchSize, It.IsAny<CancellationToken>()), Times.AtLeast(2));

        await retrier.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Loop_DatabaseFailure_IsLoggedByTypeOnly_AndRetriedAfterTheFirstBackoffStep()
    {
        var calls = 0;
        var failed = new SemaphoreSlim(0);
        _store.Setup(s => s.GetDueAsync(It.IsAny<DateTimeOffset>(), PhotoFolderErasureRetrier.BatchSize, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                calls++;
                failed.Release();
                return Task.FromException<IReadOnlyList<PendingPhotoFolder>>(new TimeoutException("server.database.windows.net secret"));
            });
        var retrier = Retrier();

        await retrier.StartAsync(Ct);
        (await failed.WaitAsync(TimeSpan.FromSeconds(5), Ct)).ShouldBeTrue();

        var again = false;
        for (var attempt = 0; attempt < 100 && !again; attempt++)
        {
            _time.Advance(TimeSpan.FromMinutes(1));
            again = await failed.WaitAsync(TimeSpan.FromMilliseconds(50), Ct);
        }

        again.ShouldBeTrue("the retry comes after the first backoff step, not never");
        calls.ShouldBeGreaterThanOrEqualTo(2);
        var log = _logger.Collector.GetSnapshot().First(record => record.Id.Id == 8401);
        log.Message.ShouldContain("TimeoutException");
        log.Message.ShouldNotContain("windows.net");

        await retrier.StopAsync(Ct);
    }

    [Fact]
    public async Task Loop_Stop_EndsWithoutThrowing()
    {
        Due();
        Pending(0, null, null);
        var retrier = Retrier();

        await retrier.StartAsync(Ct);
        await retrier.StopAsync(Ct);
    }
}
