using Main.Infrastructure.Erasure;
using Main.Infrastructure.Outbox;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Main.UnitTests.Outbox;

/// <summary>The backoff re-arm of the dispatcher (FEAT-026, ADR-0038): only while rows are pending, steps from Erasure:RetryBackoff, never on an idle Main.</summary>
public sealed class ListingStateDispatcherRearmTests : IAsyncDisposable
{
    private static readonly TimeSpan[] _steps =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(6), TimeSpan.FromHours(12)];

    private readonly FakeTimeProvider _time = new(DateTimeOffset.UnixEpoch);
    private readonly FakePass _pass = new();
    private readonly FakeLogger<ListingStateDispatcher> _logger = new();
    private readonly ListingStateDispatcher _dispatcher;
    private readonly ServiceProvider _provider;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ListingStateDispatcherRearmTests()
    {
        var services = new ServiceCollection();
        services.AddScoped<IListingStatePass>(_ => _pass);
        _provider = services.BuildServiceProvider();
        var options = Microsoft.Extensions.Options.Options.Create(new ErasureOptions { RetryBackoff = _steps });
        _dispatcher = new ListingStateDispatcher(_provider.GetRequiredService<IServiceScopeFactory>(), _logger, _time, options);
    }

    public async ValueTask DisposeAsync()
    {
        await _dispatcher.StopAsync(CancellationToken.None);
        await _provider.DisposeAsync();
    }

    private sealed class FakePass : IListingStatePass
    {
        private int _calls;

        public Queue<bool> Results { get; } = new();

        public int Calls => Volatile.Read(ref _calls);

        public Task<bool> PublishPendingAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(Results.Count > 0 && Results.Dequeue());
        }
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(5, Ct);
        }

        condition().ShouldBeTrue();
    }

    private async Task WaitForCallsAsync(int calls) => await UntilAsync(() => _pass.Calls >= calls);

    /// <summary>Lets the dispatcher run and register its wait on the fake clock.</summary>
    private static Task SettleAsync() => Task.Delay(50, Ct);

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S5")]
    public async Task FailedPasses_RearmWithTheBackoffStepsAndTheLastStepRepeats()
    {
        foreach (var _ in Enumerable.Range(0, 8))
        {
            _pass.Results.Enqueue(false);
        }

        await _dispatcher.StartAsync(Ct);
        await WaitForCallsAsync(1);

        var expected = new[] { _steps[0], _steps[1], _steps[2], _steps[3], _steps[4], _steps[5], _steps[5] };
        for (var index = 0; index < expected.Length; index++)
        {
            await SettleAsync();
            _pass.Calls.ShouldBe(index + 1, $"no pass before step {index} elapsed");
            _time.Advance(expected[index] - TimeSpan.FromSeconds(1));
            await SettleAsync();
            _pass.Calls.ShouldBe(index + 1, "not before the full step");
            _time.Advance(TimeSpan.FromSeconds(1));
            await WaitForCallsAsync(index + 2);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S5")]
    public async Task SuccessfulPass_ArmsNothing_SoAnIdleMainStaysIdle()
    {
        _pass.Results.Enqueue(true);

        await _dispatcher.StartAsync(Ct);
        await WaitForCallsAsync(1);
        await SettleAsync();
        _time.Advance(TimeSpan.FromDays(2));
        await SettleAsync();

        _pass.Calls.ShouldBe(1);
        _time.GetUtcNow().ShouldBe(DateTimeOffset.UnixEpoch.AddDays(2));
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S1")]
    public async Task SuccessAfterFailure_CancelsThePendingWait_AndResetsTheStep()
    {
        _pass.Results.Enqueue(false);
        _pass.Results.Enqueue(true);
        _pass.Results.Enqueue(false);

        await _dispatcher.StartAsync(Ct);
        await WaitForCallsAsync(1);
        await SettleAsync();

        _dispatcher.Notify();
        await WaitForCallsAsync(2);
        await SettleAsync();
        _time.Advance(TimeSpan.FromHours(13));
        await SettleAsync();
        _pass.Calls.ShouldBe(2, "the success cancelled the wait of the first failure");

        _dispatcher.Notify();
        await WaitForCallsAsync(3);
        await SettleAsync();
        _time.Advance(_steps[0]);
        await WaitForCallsAsync(4);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S1")]
    public async Task SecondFailureWhileAWaitIsPending_DoesNotStartASecondWait()
    {
        _pass.Results.Enqueue(false);
        _pass.Results.Enqueue(false);
        _pass.Results.Enqueue(true);

        await _dispatcher.StartAsync(Ct);
        await WaitForCallsAsync(1);
        await SettleAsync();
        _dispatcher.Notify();
        await WaitForCallsAsync(2);
        await SettleAsync();

        _time.Advance(_steps[0]);
        await WaitForCallsAsync(3);
        await SettleAsync();
        _pass.Calls.ShouldBe(3);
        _time.Advance(TimeSpan.FromHours(13));
        await SettleAsync();
        _pass.Calls.ShouldBe(3, "one wait only, and the success armed nothing");
    }

    [Fact]
    public async Task Shutdown_StopsThePendingWait()
    {
        _pass.Results.Enqueue(false);

        await _dispatcher.StartAsync(Ct);
        await WaitForCallsAsync(1);
        await SettleAsync();
        await _dispatcher.StopAsync(Ct);
        _time.Advance(TimeSpan.FromHours(13));
        await SettleAsync();

        _pass.Calls.ShouldBe(1);
    }
}
