using Auth.Infrastructure.DeletionConfirmations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.DeletionConfirmations;

/// <summary>
/// The hosted loop around the pass (FEAT-012 T7): one repair and one pass at start-up, no timer while the table is empty, a wake-up at the time the
/// pass named or on the signal, a data-access failure logged by type and retried after the first backoff step, a clean stop.
/// </summary>
public sealed class DeletionConfirmationDispatcherTests : IDisposable
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IDeletionConfirmationStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IDeletionConfirmationPass> _pass = new(MockBehavior.Strict);
    private readonly DeletionConfirmationSignal _signal = new();
    private readonly DeletionConfirmationOptions _options = new();
    private readonly FakeLogger<DeletionConfirmationDispatcher> _logger = new();
    private readonly ServiceProvider _services;

    public DeletionConfirmationDispatcherTests()
    {
        var collection = new ServiceCollection();
        collection.AddScoped(_ => _store.Object);
        collection.AddScoped(_ => _pass.Object);
        _services = collection.BuildServiceProvider();
    }

    public void Dispose() => _services.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateTimeOffset Now => _time.GetUtcNow();

    private DeletionConfirmationDispatcher Dispatcher() => new(
        _services.GetRequiredService<IServiceScopeFactory>(),
        _signal,
        Options.Create(_options),
        _time,
        _logger);

    private void RepairAnswers() =>
        _store.Setup(s => s.RepairCompletedAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(0);

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public async Task Loop_EmptyTable_RepairsAndPassesOnceAtStart_ThenWaitsForTheSignalOnly_NoTimer()
    {
        var passes = 0;
        var passed = new SemaphoreSlim(0);
        RepairAnswers();
        _pass.Setup(p => p.RunPassAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            Interlocked.Increment(ref passes);
            passed.Release();
            return Task.FromResult<DateTimeOffset?>(null);
        });
        var dispatcher = Dispatcher();

        await dispatcher.StartAsync(Ct);
        (await passed.WaitAsync(TimeSpan.FromSeconds(5), Ct)).ShouldBeTrue("the start-up pass runs");

        _time.Advance(TimeSpan.FromDays(3));
        await Task.Delay(100, Ct);
        passes.ShouldBe(1, "with an empty table no timer wakes the database");

        _signal.Notify();
        (await passed.WaitAsync(TimeSpan.FromSeconds(5), Ct)).ShouldBeTrue("a completed erasure wakes the dispatcher");
        passes.ShouldBe(2);

        await dispatcher.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S3")]
    public async Task Loop_TheStartUpRepairRunsOnce_NotBeforeEveryPass()
    {
        var passed = new SemaphoreSlim(0);
        RepairAnswers();
        _pass.Setup(p => p.RunPassAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            passed.Release();
            return Task.FromResult<DateTimeOffset?>(null);
        });
        var dispatcher = Dispatcher();

        await dispatcher.StartAsync(Ct);
        (await passed.WaitAsync(TimeSpan.FromSeconds(5), Ct)).ShouldBeTrue();
        _signal.Notify();
        (await passed.WaitAsync(TimeSpan.FromSeconds(5), Ct)).ShouldBeTrue();
        await dispatcher.StopAsync(Ct);

        _store.Verify(s => s.RepairCompletedAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public async Task Loop_WakesAtTheTimeThePassNamed()
    {
        var passes = 0;
        var passed = new SemaphoreSlim(0);
        RepairAnswers();
        _pass.Setup(p => p.RunPassAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            var number = Interlocked.Increment(ref passes);
            passed.Release();
            return Task.FromResult<DateTimeOffset?>(number == 1 ? Now.AddMinutes(5) : null);
        });
        var dispatcher = Dispatcher();

        await dispatcher.StartAsync(Ct);
        (await passed.WaitAsync(TimeSpan.FromSeconds(5), Ct)).ShouldBeTrue();

        _time.Advance(TimeSpan.FromMinutes(4));
        await Task.Delay(100, Ct);
        passes.ShouldBe(1, "not before the named time");

        var second = false;
        for (var attempt = 0; attempt < 100 && !second; attempt++)
        {
            _time.Advance(TimeSpan.FromMinutes(1));
            second = await passed.WaitAsync(TimeSpan.FromMilliseconds(50), Ct);
        }

        second.ShouldBeTrue("the next pass runs when the named time is reached");
        await dispatcher.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public async Task Loop_DatabaseFailure_IsLoggedByTypeOnly_AndRetriedAfterTheFirstBackoffStep()
    {
        var calls = 0;
        var failed = new SemaphoreSlim(0);
        _store.Setup(s => s.RepairCompletedAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(() =>
        {
            Interlocked.Increment(ref calls);
            failed.Release();
            return Task.FromException<int>(new TimeoutException("server.database.windows.net secret"));
        });
        var dispatcher = Dispatcher();

        await dispatcher.StartAsync(Ct);
        (await failed.WaitAsync(TimeSpan.FromSeconds(5), Ct)).ShouldBeTrue();

        var again = false;
        for (var attempt = 0; attempt < 100 && !again; attempt++)
        {
            _time.Advance(TimeSpan.FromSeconds(30));
            again = await failed.WaitAsync(TimeSpan.FromMilliseconds(50), Ct);
        }

        again.ShouldBeTrue("the retry comes after the first backoff step (the repair is not skipped because it failed)");
        calls.ShouldBeGreaterThanOrEqualTo(2);
        var log = _logger.Collector.GetSnapshot().First(record => record.Id.Id == 3705);
        log.Level.ShouldBe(Microsoft.Extensions.Logging.LogLevel.Warning);
        log.Message.ShouldContain("TimeoutException");
        log.Message.ShouldNotContain("windows.net");

        await dispatcher.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S9")]
    public async Task Loop_CapturingDisabled_LogsItOnceAtStart()
    {
        _options.Enabled = false;
        var passed = new SemaphoreSlim(0);
        RepairAnswers();
        _pass.Setup(p => p.RunPassAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            passed.Release();
            return Task.FromResult<DateTimeOffset?>(null);
        });
        var dispatcher = Dispatcher();

        await dispatcher.StartAsync(Ct);
        (await passed.WaitAsync(TimeSpan.FromSeconds(5), Ct)).ShouldBeTrue();
        _signal.Notify();
        (await passed.WaitAsync(TimeSpan.FromSeconds(5), Ct)).ShouldBeTrue();
        await dispatcher.StopAsync(Ct);

        var log = _logger.Collector.GetSnapshot().Where(record => record.Id.Id == 3706).ShouldHaveSingleItem();
        log.Level.ShouldBe(Microsoft.Extensions.Logging.LogLevel.Information);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S9")]
    public async Task Loop_CapturingEnabled_LogsNothingAboutItAtStart()
    {
        var passed = new SemaphoreSlim(0);
        RepairAnswers();
        _pass.Setup(p => p.RunPassAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            passed.Release();
            return Task.FromResult<DateTimeOffset?>(null);
        });
        var dispatcher = Dispatcher();

        await dispatcher.StartAsync(Ct);
        (await passed.WaitAsync(TimeSpan.FromSeconds(5), Ct)).ShouldBeTrue();
        await dispatcher.StopAsync(Ct);

        _logger.Collector.GetSnapshot().ShouldNotContain(record => record.Id.Id == 3706);
    }

    [Fact]
    public async Task Loop_Stop_EndsWithoutThrowing()
    {
        RepairAnswers();
        _pass.Setup(p => p.RunPassAsync(It.IsAny<CancellationToken>())).ReturnsAsync((DateTimeOffset?)null);
        var dispatcher = Dispatcher();

        await dispatcher.StartAsync(Ct);
        await dispatcher.StopAsync(Ct);
    }
}
