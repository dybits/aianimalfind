using Main.Application.ContactRequests.Expiry;
using Main.Infrastructure.ContactRequests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.ContactRequests;

/// <summary>
/// The in-process expiry loop (FEAT-011 T26): one scan at start (what expired while the service was down), sleeps until the time the pass
/// named, a signal wakes it earlier, no open request means no timer, a failing pass is repeated and the loop survives, the stop token ends it.
/// </summary>
public sealed class ContactRequestExpiryWorkerTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);

    private readonly Mock<IContactRequestExpiryPass> _pass = new();
    private readonly FakeTimeProvider _time = new(_now);
    private readonly FakeLogger<ContactRequestExpiryWorker> _logger = new();
    private readonly ContactRequestExpirySignal _signal = new();
    private readonly SemaphoreSlim _passes = new(0);
    private readonly Queue<Func<DateTimeOffset?>> _results = new();
    private readonly ServiceProvider _services;
    private int _calls;

    public ContactRequestExpiryWorkerTests()
    {
        _pass.Setup(p => p.RunPassAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Interlocked.Increment(ref _calls);
                var result = _results.Count > 1 ? _results.Dequeue() : _results.Peek();
                try
                {
                    return Task.FromResult(result());
                }
                finally
                {
                    _passes.Release();
                }
            });
        var collection = new ServiceCollection();
        collection.AddScoped(_ => _pass.Object);
        _services = collection.BuildServiceProvider();
    }

    public void Dispose()
    {
        _services.Dispose();
        _passes.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ContactRequestExpiryWorker Worker() => new(_services.GetRequiredService<IServiceScopeFactory>(), _signal, _time, _logger);

    private async Task<bool> WaitForPassAsync() => await _passes.WaitAsync(TimeSpan.FromSeconds(5), Ct);

    private async Task<bool> AdvanceUntilPassAsync(TimeSpan step)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            _time.Advance(step);
            if (await _passes.WaitAsync(TimeSpan.FromMilliseconds(25), Ct))
            {
                return true;
            }
        }

        return false;
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-NoIdleDb")]
    public async Task Loop_NothingOpen_ScansOnceAtStart_ThenWaitsForTheSignalOnly_NoTimer()
    {
        _results.Enqueue(() => null);
        var worker = Worker();

        await worker.StartAsync(Ct);
        (await WaitForPassAsync()).ShouldBeTrue("the start-up scan runs");

        _time.Advance(TimeSpan.FromDays(10));
        await Task.Delay(100, Ct);
        _calls.ShouldBe(1, "with no open request no timer wakes the database");

        _signal.Notify();
        (await WaitForPassAsync()).ShouldBeTrue("a new request wakes the worker");
        _calls.ShouldBe(2);

        await worker.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-5")]
    public async Task Loop_SleepsUntilTheNextExpiry_NotBefore()
    {
        _results.Enqueue(() => _now.AddHours(6));
        _results.Enqueue(() => null);
        var worker = Worker();

        await worker.StartAsync(Ct);
        (await WaitForPassAsync()).ShouldBeTrue();

        _time.Advance(TimeSpan.FromHours(5));
        await Task.Delay(100, Ct);
        _calls.ShouldBe(1, "the pass named a wake-up six hours ahead");

        (await AdvanceUntilPassAsync(TimeSpan.FromMinutes(5))).ShouldBeTrue("the second pass runs once the time is reached");
        _time.GetUtcNow().ShouldBeGreaterThanOrEqualTo(_now.AddHours(6));

        await worker.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-5")]
    public async Task Loop_ANewRequest_WakesItBeforeTheOldWakeUpTime()
    {
        _results.Enqueue(() => _now.AddDays(5));
        _results.Enqueue(() => null);
        var worker = Worker();

        await worker.StartAsync(Ct);
        (await WaitForPassAsync()).ShouldBeTrue();
        await Task.Delay(50, Ct);

        _signal.Notify();

        (await WaitForPassAsync()).ShouldBeTrue("the new request may expire before the old wake-up");
        _time.GetUtcNow().ShouldBe(_now);

        await worker.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-NoIdleDb")]
    public async Task Loop_AWakeUpThatIsDueAtOnce_StillWaitsTheMinimumGap_SoItCannotSpin()
    {
        _results.Enqueue(() => _now);
        _results.Enqueue(() => null);
        var worker = Worker();

        await worker.StartAsync(Ct);
        (await WaitForPassAsync()).ShouldBeTrue();
        await Task.Delay(100, Ct);
        _calls.ShouldBe(1);

        (await AdvanceUntilPassAsync(TimeSpan.FromMilliseconds(500))).ShouldBeTrue();
        _time.GetUtcNow().ShouldBeGreaterThanOrEqualTo(_now + ContactRequestExpiryWorker.MinimumGap);

        await worker.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Loop_AWakeUpSixtyDaysAway_DoesNotCrashTheWorker_ItSleepsInShortSteps()
    {
        _results.Enqueue(() => _now.AddDays(60));
        _results.Enqueue(() => null);
        var worker = Worker();

        await worker.StartAsync(Ct);
        (await WaitForPassAsync()).ShouldBeTrue();
        await Task.Delay(100, Ct);
        _calls.ShouldBe(1);

        (await AdvanceUntilPassAsync(TimeSpan.FromHours(6))).ShouldBeTrue("the worker woke after at most the maximum wait and ran another pass");
        (_time.GetUtcNow() - _now).ShouldBeLessThanOrEqualTo(ContactRequestExpiryWorker.MaximumWait + TimeSpan.FromHours(6));

        await worker.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Loop_AFailingPass_IsLoggedByTypeOnly_RepeatedLater_AndTheLoopSurvives()
    {
        _results.Enqueue(() => throw new TimeoutException("server.database.windows.net secret author.private@example.org"));
        _results.Enqueue(() => null);
        var worker = Worker();

        await worker.StartAsync(Ct);
        (await WaitForPassAsync()).ShouldBeTrue();
        _time.Advance(TimeSpan.FromSeconds(30));
        await Task.Delay(100, Ct);
        _calls.ShouldBe(1, "the retry comes after a minute, not at once");

        (await AdvanceUntilPassAsync(TimeSpan.FromSeconds(30))).ShouldBeTrue("the retry comes, the worker did not stop");

        var log = _logger.Collector.GetSnapshot().First(record => record.Id.Id == 8401);
        log.Message.ShouldContain("TimeoutException");
        log.Message.ShouldNotContain("windows.net");
        log.Message.ShouldNotContain("example.org");

        await worker.StopAsync(Ct);
    }

    [Fact]
    public async Task Loop_Stop_EndsWithoutThrowing_WhetherItWaitsForASignalOrATimer()
    {
        _results.Enqueue(() => _now.AddHours(1));
        var timer = Worker();
        await timer.StartAsync(Ct);
        (await WaitForPassAsync()).ShouldBeTrue();
        await timer.StopAsync(Ct);

        _results.Clear();
        _results.Enqueue(() => null);
        var idle = Worker();
        await idle.StartAsync(Ct);
        (await WaitForPassAsync()).ShouldBeTrue();
        await idle.StopAsync(Ct);
    }

    [Fact]
    public async Task Pass_RunsInAFreshScopeEachTime()
    {
        var scopes = new Mock<IServiceScopeFactory>();
        var created = 0;
        scopes.Setup(f => f.CreateScope()).Returns(() =>
        {
            created++;
            return _services.CreateScope();
        });
        var worker = new ContactRequestExpiryWorker(scopes.Object, _signal, _time, _logger);
        _results.Enqueue(() => null);

        await worker.RunPassAsync(Ct);
        await worker.RunPassAsync(Ct);

        _calls.ShouldBe(2);
        created.ShouldBe(2);
    }
}
