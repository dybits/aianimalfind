using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Erasure;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Erasure;

/// <summary>The delivery retrier (FEAT-010 US-2 Main down): start-up scan, backoff, no timer when nothing is pending, never gives up, log levels.</summary>
public sealed class ErasureDeliveryRetrierTests : IDisposable
{
    private static readonly Guid _a = Guid.Parse("11111111-0000-0000-0000-00000000000a");
    private static readonly Guid _b = Guid.Parse("11111111-0000-0000-0000-00000000000b");

    private readonly Mock<IPendingErasureStore> _rows = new(MockBehavior.Strict);
    private readonly Mock<IMainErasureDelivery> _delivery = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 27, 12, 0, 0, TimeSpan.Zero));
    private readonly AuditHarness _audit = new();
    private readonly FakeLogger<ErasureDeliveryRetrier> _logger = new();
    private readonly ErasureDeliverySignal _signal = new();
    private readonly ServiceProvider _services;

    public ErasureDeliveryRetrierTests()
    {
        var collection = new ServiceCollection();
        collection.AddScoped(_ => _rows.Object);
        collection.AddScoped(_ => _delivery.Object);
        _services = collection.BuildServiceProvider();
    }

    public void Dispose()
    {
        _services.Dispose();
        _audit.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateTimeOffset Now => _time.GetUtcNow();

    private ErasureDeliveryRetrier Retrier() => new(
        _services.GetRequiredService<IServiceScopeFactory>(),
        _signal,
        Options.Create(ErasureTestOptions.Valid()),
        _time,
        _audit.Audit,
        _logger);

    private void Pending(int count, DateTimeOffset? oldest, DateTimeOffset? earliestNext)
    {
        _rows.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new PendingErasureSummary(count, oldest));
        _rows.Setup(s => s.GetEarliestNextAttemptAsync(It.IsAny<CancellationToken>())).ReturnsAsync(earliestNext);
    }

    private void Due(params PendingErasure[] rows) =>
        _rows.Setup(s => s.GetDueAsync(It.IsAny<DateTimeOffset>(), ErasureDeliveryRetrier.BatchSize, It.IsAny<CancellationToken>())).ReturnsAsync(rows);

    private IReadOnlyList<FakeLogRecord> OperationalLogs() => [.. _audit.Logs.GetSnapshot().Where(record => record.Id.Id == 3602)];

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public async Task Pass_DeliversEveryDueRowInTheOrderOfTheQuery_AndAsksForAtMostOneHundred()
    {
        var order = new List<Guid>();
        Due(new PendingErasure(_a, 0, Now.AddHours(-5)), new PendingErasure(_b, 3, Now.AddHours(-1)));
        _delivery.Setup(d => d.TryDeliverAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, CancellationToken>((id, _) => order.Add(id))
            .ReturnsAsync(true);
        Pending(0, null, null);

        var next = await Retrier().RunPassAsync(Ct);

        order.ShouldBe([_a, _b]);
        next.ShouldBeNull("nothing pending after the pass");
        ErasureDeliveryRetrier.BatchSize.ShouldBe(100);
        _rows.Verify(s => s.GetEarliestNextAttemptAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public async Task Pass_FailedDelivery_LeavesTheNextAttemptToTheDeliveryAndReturnsTheEarliestOne()
    {
        Due(new PendingErasure(_a, 1, Now.AddHours(-1)));
        _delivery.Setup(d => d.TryDeliverAsync(_a, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        Pending(1, Now.AddHours(-1), Now.AddMinutes(5));

        var next = await Retrier().RunPassAsync(Ct);

        next.ShouldBe(Now.AddMinutes(5));
        _delivery.Verify(d => d.TryDeliverAsync(_a, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public async Task Pass_SetsTheGaugeToThePendingCount_AndZeroWhenNothingIsPending()
    {
        Due();
        Pending(3, Now.AddHours(-2), Now.AddMinutes(1));
        using var gauge = new Microsoft.Extensions.Diagnostics.Metrics.Testing.MetricCollector<int>(_audit.MeterFactory, AuthMetrics.MeterName, "auth.erasure.pending");
        var retrier = Retrier();

        await retrier.RunPassAsync(Ct);
        gauge.RecordObservableInstruments();
        gauge.LastMeasurement!.Value.ShouldBe(3);

        Pending(0, null, null);
        await retrier.RunPassAsync(Ct);
        gauge.RecordObservableInstruments();
        gauge.LastMeasurement!.Value.ShouldBe(0);
    }

    [Theory]
    [InlineData(3, LogLevel.Information)]
    [InlineData(7, LogLevel.Warning)]
    [InlineData(20, LogLevel.Warning)]
    [InlineData(25, LogLevel.Error)]
    [InlineData(29, LogLevel.Error)]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public async Task Pass_LogsThePendingCountAndAgeWithALevelThatRisesWithTheAge(int ageDays, LogLevel expected)
    {
        Due();
        Pending(2, Now.AddDays(-ageDays), Now.AddMinutes(1));

        await Retrier().RunPassAsync(Ct);

        var log = OperationalLogs().ShouldHaveSingleItem();
        log.Level.ShouldBe(expected);
        log.Message.ShouldBe($"2 account erasures are still pending in Main; the oldest was requested {ageDays * 24} hours ago.");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public async Task Pass_NothingPending_LogsNothing()
    {
        Due();
        Pending(0, null, null);

        await Retrier().RunPassAsync(Ct);

        OperationalLogs().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public async Task Pass_NeverGivesUp_ARowOlderThanTheErrorThresholdIsStillDelivered()
    {
        Due(new PendingErasure(_a, 200, Now.AddDays(-29)));
        _delivery.Setup(d => d.TryDeliverAsync(_a, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        Pending(1, Now.AddDays(-29), Now.AddHours(12));

        var next = await Retrier().RunPassAsync(Ct);

        next.ShouldBe(Now.AddHours(12));
        _delivery.Verify(d => d.TryDeliverAsync(_a, It.IsAny<CancellationToken>()), Times.Once);
        OperationalLogs().ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Error);
    }

    // --- the loop -----------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public async Task Loop_NothingPending_ScansOnceAtStartAndThenWaitsForTheSignalOnly_NoTimer()
    {
        var dueCalls = 0;
        var passed = new SemaphoreSlim(0);
        _rows.Setup(s => s.GetDueAsync(It.IsAny<DateTimeOffset>(), ErasureDeliveryRetrier.BatchSize, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Interlocked.Increment(ref dueCalls);
                return Task.FromResult<IReadOnlyList<PendingErasure>>([]);
            });
        _rows.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                passed.Release();
                return Task.FromResult(new PendingErasureSummary(0, null));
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
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public async Task Loop_PendingRow_IsRetriedWhenItsNextAttemptIsDue()
    {
        var dueCalls = 0;
        var passed = new SemaphoreSlim(0);
        _rows.Setup(s => s.GetDueAsync(It.IsAny<DateTimeOffset>(), ErasureDeliveryRetrier.BatchSize, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Interlocked.Increment(ref dueCalls);
                return Task.FromResult<IReadOnlyList<PendingErasure>>([]);
            });
        var summaries = new Queue<PendingErasureSummary>([new PendingErasureSummary(1, Now), new PendingErasureSummary(0, null)]);
        _rows.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                passed.Release();
                return Task.FromResult(summaries.Count > 1 ? summaries.Dequeue() : summaries.Peek());
            });
        _rows.Setup(s => s.GetEarliestNextAttemptAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Now.AddMinutes(1));
        var retrier = Retrier();

        await retrier.StartAsync(Ct);
        (await passed.WaitAsync(TimeSpan.FromSeconds(5), Ct)).ShouldBeTrue("the start-up scan runs");

        var second = false;
        for (var attempt = 0; attempt < 100 && !second; attempt++)
        {
            _time.Advance(TimeSpan.FromMinutes(1));
            second = await passed.WaitAsync(TimeSpan.FromMilliseconds(50), Ct);
        }

        second.ShouldBeTrue("the row is tried again when its next attempt is due");
        dueCalls.ShouldBeGreaterThanOrEqualTo(2);

        await retrier.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public async Task Loop_DatabaseFailure_IsLoggedByTypeOnly_AndRetriedAfterTheFirstBackoffStep()
    {
        var calls = 0;
        var failed = new SemaphoreSlim(0);
        _rows.Setup(s => s.GetDueAsync(It.IsAny<DateTimeOffset>(), ErasureDeliveryRetrier.BatchSize, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Interlocked.Increment(ref calls);
                failed.Release();
                return Task.FromException<IReadOnlyList<PendingErasure>>(new TimeoutException("server.database.windows.net secret"));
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
        var log = _logger.Collector.GetSnapshot().First(record => record.Id.Id == 3603);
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
