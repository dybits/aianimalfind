using Main.Application.Listings.Retention;
using Main.Infrastructure.Retention;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Retention;

/// <summary>The purge worker loop (FEAT-028): start delay, signal, interval, a failing pass never kills it, <c>Enabled=false</c> does nothing, cancellation exits.</summary>
public sealed class ListingRetentionWorkerTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeLogger<ListingRetentionWorker> _logger = new();
    private readonly ListingRetentionSignal _signal = new();
    private readonly Mock<IListingRetentionPass> _pass = new(MockBehavior.Strict);
    private readonly RetentionOptions _options = new();
    private int _runs;

    private ListingRetentionWorker Worker()
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => _pass.Object);
        var provider = services.BuildServiceProvider();
        return new ListingRetentionWorker(provider.GetRequiredService<IServiceScopeFactory>(), _signal, Options.Create(_options), _time, _logger);
    }

    private void PassCounts() =>
        _pass.Setup(p => p.RunAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            Interlocked.Increment(ref _runs);
            return Task.FromResult(new RetentionPassResult(0, 0, 0, 0, new PurgePassResult(0, 0, false, 0, TimeSpan.Zero)));
        });

    /// <summary>Lets the loop reach its next wait: a bounded real-time poll until <paramref name="done"/> holds, then a short pause for the timer to be registered. Never used to move the fake clock.</summary>
    private static async Task Settle(Func<bool>? done = null)
    {
        for (var i = 0; i < 1000 && done is not null && !done(); i++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(5), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        await Task.Delay(TimeSpan.FromMilliseconds(30), TimeProvider.System, TestContext.Current.CancellationToken);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S5")]
    public async Task Start_WaitsTheStartDelay_ThenRunsOnePass()
    {
        PassCounts();
        using var worker = Worker();
        await worker.StartAsync(TestContext.Current.CancellationToken);
        await Settle();

        _runs.ShouldBe(0, "the host is not held up and nothing runs before the delay");
        _time.Advance(_options.StartDelay);
        await Settle(() => _runs >= 1);

        _runs.ShouldBe(1);
        await worker.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public async Task Signal_WakesTheWorkerBeforeTheInterval()
    {
        PassCounts();
        using var worker = Worker();
        await worker.StartAsync(TestContext.Current.CancellationToken);
        await Settle();
        _time.Advance(_options.StartDelay);
        await Settle(() => _runs >= 1);
        _runs.ShouldBe(1);

        _signal.Notify();
        await Settle(() => _runs >= 2);

        _runs.ShouldBe(2);
        await worker.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S5")]
    public async Task Interval_RunsAnotherPassWhileAwake_ButNotBefore()
    {
        PassCounts();
        using var worker = Worker();
        await worker.StartAsync(TestContext.Current.CancellationToken);
        await Settle();
        _time.Advance(_options.StartDelay);
        await Settle(() => _runs >= 1);

        _time.Advance(_options.PassInterval - TimeSpan.FromSeconds(1));
        await Settle();
        _runs.ShouldBe(1);

        _time.Advance(TimeSpan.FromSeconds(1));
        await Settle(() => _runs >= 2);
        _runs.ShouldBe(2);
        await worker.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S5")]
    public async Task APassThatThrows_IsLoggedByTypeOnly_AndTheLoopGoesOn()
    {
        _pass.Setup(p => p.RunAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            Interlocked.Increment(ref _runs);
            throw new InvalidOperationException("Server=tcp:secret.database.windows.net");
        });
        using var worker = Worker();
        await worker.StartAsync(TestContext.Current.CancellationToken);
        await Settle();
        _time.Advance(_options.StartDelay);
        await Settle(() => _runs >= 1);

        _signal.Notify();
        await Settle(() => _runs >= 2);

        _runs.ShouldBe(2, "the worker survived the failure and ran again at the signal");
        var record = _logger.Collector.GetSnapshot().First(r => r.Id.Id == 8401);
        record.Message.ShouldContain("InvalidOperationException");
        record.Message.ShouldNotContain("secret");
        record.Exception.ShouldBeNull();
        await worker.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Config")]
    public async Task Disabled_DoesNothingAtAll()
    {
        _options.Enabled = false;
        PassCounts();
        using var worker = Worker();

        await worker.StartAsync(TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromDays(2));
        _signal.Notify();
        await Settle();

        _runs.ShouldBe(0);
        await worker.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Stop_DuringTheStartDelay_ExitsWithoutAPass()
    {
        PassCounts();
        using var worker = Worker();
        await worker.StartAsync(TestContext.Current.CancellationToken);
        await Settle();

        await worker.StopAsync(TestContext.Current.CancellationToken);

        _runs.ShouldBe(0);
    }

    [Fact]
    public async Task Stop_WhileWaitingForTheNextPass_Exits()
    {
        PassCounts();
        using var worker = Worker();
        await worker.StartAsync(TestContext.Current.CancellationToken);
        await Settle();
        _time.Advance(_options.StartDelay);
        await Settle(() => _runs >= 1);

        await worker.StopAsync(TestContext.Current.CancellationToken);

        _runs.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S7")]
    public void NoEndpointStartsAPass_TheWorkerHasNoPublicTrigger()
    {
        typeof(IListingRetentionSignal).GetMethods().Select(m => m.Name).ShouldBe(["Notify"]);
        typeof(ListingRetentionWorker).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            .ShouldBeEmpty("the only entry points are the hosted-service ones inherited from BackgroundService");
    }
}
