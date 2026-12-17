using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.UnverifiedRemoval;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.UnverifiedRemoval;

/// <summary>
/// The loop around the pass (FEAT-040, ADR-0043): the start delay, one scope per pass, a pass that throws does not end the loop, the host's cancellation does,
/// and <c>Mode = Off</c> never touches the database. The timing is the fake clock; nothing sleeps.
/// </summary>
public sealed class UnverifiedRemovalWorkerTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(_now);
    private readonly Mock<IUnverifiedRemovalStore> _store = new(MockBehavior.Strict);
    private readonly AuditHarness _audit = new();
    private readonly FakeLogger<UnverifiedRemovalWorker> _logger = new();
    private int _scopes;

    public void Dispose() => _audit.Dispose();

    private UnverifiedRemovalWorker Worker(UnverifiedRemovalMode mode)
    {
        var runner = new Mock<ITransactionRunner>(MockBehavior.Strict);
        runner.Setup(r => r.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<bool>> operation, CancellationToken token) => operation(token));
        var options = TestRemoval.With(mode);

        var services = new ServiceCollection();
        services.AddScoped(_ =>
        {
            _scopes++;
            return new UnverifiedRemovalPass(
                _store.Object,
                runner.Object,
                Mock.Of<IMainRemovalCheck>(MockBehavior.Strict),
                Mock.Of<IUnverifiedAccountEraser>(MockBehavior.Strict),
                options,
                _time,
                new UnverifiedRemovalMetrics(_audit.MeterFactory),
                new FakeLogger<UnverifiedRemovalPass>());
        });
        var provider = services.BuildServiceProvider();

        return new UnverifiedRemovalWorker(provider.GetRequiredService<IServiceScopeFactory>(), options, _time, _logger);
    }

    private void QuietDatabase(Func<DateTimeOffset>? clock = null)
    {
        _store.Setup(s => s.GetDatabaseTimeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => clock?.Invoke() ?? _time.GetUtcNow());
        _store.Setup(s => s.LockRunStateAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new RunState(null, null));
        _store.Setup(s => s.ClearStaffMomentsAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _store.Setup(s => s.SetRunAsync(It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _store.Setup(s => s.ListWithoutMomentAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _store.Setup(s => s.CountDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(0);
        _store.Setup(s => s.ListDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
    }

    private static async Task UntilAsync(Func<bool> condition, Func<string>? describe = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            DateTime.UtcNow.ShouldBeLessThan(deadline, "the condition was not reached " + describe?.Invoke());
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Lets the loop get from the end of a pass to its next wait on the fake clock (the real clock only gives it a moment to run).</summary>
    private static Task SettleAsync() => Task.Delay(150, TestContext.Current.CancellationToken);

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S7")]
    public async Task ModeOff_EndsAtOnce_NeverCreatesAScope_NeverTouchesTheDatabase()
    {
        var worker = Worker(UnverifiedRemovalMode.Off);

        await worker.StartAsync(TestContext.Current.CancellationToken);
        await worker.ExecuteTask!;
        await worker.StopAsync(TestContext.Current.CancellationToken);

        _scopes.ShouldBe(0);
        _store.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public async Task ThePassStartsNinetySecondsAfterTheStart_NotBefore()
    {
        QuietDatabase();
        var worker = Worker(UnverifiedRemovalMode.Remove);

        await worker.StartAsync(TestContext.Current.CancellationToken);
        await SettleAsync();
        _time.Advance(TimeSpan.FromSeconds(89));
        await Task.Delay(50, TestContext.Current.CancellationToken);

        _scopes.ShouldBe(0, "89 seconds are not enough");

        _time.Advance(TimeSpan.FromSeconds(1));
        await UntilAsync(() => _scopes == 1);
        await worker.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public async Task AfterAPass_TheWorkerWaitsTwentyHours_ThenRunsInAFreshScope()
    {
        QuietDatabase();
        var worker = Worker(UnverifiedRemovalMode.Remove);
        await worker.StartAsync(TestContext.Current.CancellationToken);
        await SettleAsync();
        _time.Advance(TimeSpan.FromSeconds(90));
        await UntilAsync(() => _scopes == 1);
        await SettleAsync();

        _time.Advance(TimeSpan.FromHours(19));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        _scopes.ShouldBe(1);

        _time.Advance(TimeSpan.FromHours(1));
        await UntilAsync(() => _scopes == 2, () => string.Join(" | ", _logger.Collector.GetSnapshot().Select(r => r.Message)) + " scopes=" + _scopes);
        await worker.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task APassThatThrows_IsLoggedByTypeOnly_AndTheLoopGoesOnAfterAnHour()
    {
        var calls = 0;
        _store.Setup(s => s.GetDatabaseTimeAsync(It.IsAny<CancellationToken>()))
            .Returns(() => ++calls == 1 ? throw new InvalidOperationException("secret.person@example.test") : Task.FromResult(_time.GetUtcNow()));
        _store.Setup(s => s.LockRunStateAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new RunState(null, _time.GetUtcNow().AddDays(1)));
        var worker = Worker(UnverifiedRemovalMode.Remove);

        await worker.StartAsync(TestContext.Current.CancellationToken);
        await SettleAsync();
        _time.Advance(TimeSpan.FromSeconds(90));
        await UntilAsync(() => _scopes == 1);
        await UntilAsync(() => _logger.Collector.Count == 1);
        await SettleAsync();

        var line = _logger.Collector.GetSnapshot().Single();
        line.Id.Id.ShouldBe(3917);
        line.Message.ShouldContain("InvalidOperationException");
        line.Message.ShouldNotContain("secret.person");

        _time.Advance(TimeSpan.FromHours(1));
        await UntilAsync(() => _scopes == 2);
        await worker.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public async Task TheHostsCancellation_EndsTheLoopQuietly_DuringTheStartDelayAndTheWait()
    {
        QuietDatabase();
        var worker = Worker(UnverifiedRemovalMode.Remove);
        await worker.StartAsync(TestContext.Current.CancellationToken);

        await worker.StopAsync(TestContext.Current.CancellationToken);

        worker.ExecuteTask!.IsCompleted.ShouldBeTrue();
        worker.ExecuteTask.IsFaulted.ShouldBeFalse();
        _scopes.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public async Task RunPassSafely_ReturnsTheHourRetry_WhenThePassFails_AndPropagatesTheCancellation()
    {
        _store.Setup(s => s.GetDatabaseTimeAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());
        var worker = Worker(UnverifiedRemovalMode.Remove);

        (await worker.RunPassSafelyAsync(TestContext.Current.CancellationToken)).ShouldBe(TimeSpan.FromHours(1));

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        _store.Setup(s => s.GetDatabaseTimeAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException(cancelled.Token));
        await Should.ThrowAsync<OperationCanceledException>(() => worker.RunPassSafelyAsync(cancelled.Token));
    }
}
