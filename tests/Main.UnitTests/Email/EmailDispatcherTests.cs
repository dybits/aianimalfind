using Main.Application.Email;
using Main.Infrastructure.Email;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Email;

/// <summary>
/// The in-process dispatcher loop (FEAT-011 T9): one scan at start, sleeps until the time the pass named, a signal wakes it earlier,
/// nothing pending means no timer, a failing pass is repeated after the first backoff step, the stop token ends it.
/// </summary>
public sealed class EmailDispatcherTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);

    private readonly Mock<IEmailDispatchPass> _pass = new();
    private readonly FakeTimeProvider _time = new(_now);
    private readonly FakeLogger<EmailDispatcher> _logger = new();
    private readonly EmailDispatchSignal _signal = new();
    private readonly SemaphoreSlim _passes = new(0);
    private readonly Queue<Func<DateTimeOffset?>> _results = new();
    private readonly ServiceProvider _services;
    private int _calls;

    public EmailDispatcherTests()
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

    private EmailDispatcher Dispatcher() => new(
        _services.GetRequiredService<IServiceScopeFactory>(),
        _signal,
        Options.Create(new EmailOptions()),
        _time,
        _logger);

    private static async Task<bool> WaitForPassAsync(SemaphoreSlim passes) => await passes.WaitAsync(TimeSpan.FromSeconds(5), Ct);

    /// <summary>Advances fake time in steps until another pass runs (the timer may be created just after the first advance).</summary>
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
    public async Task Loop_NothingPending_ScansOnceAtStart_ThenWaitsForTheSignalOnly_NoTimer()
    {
        _results.Enqueue(() => null);
        var dispatcher = Dispatcher();

        await dispatcher.StartAsync(Ct);
        (await WaitForPassAsync(_passes)).ShouldBeTrue("the start-up scan runs");

        _time.Advance(TimeSpan.FromDays(3));
        await Task.Delay(100, Ct);
        _calls.ShouldBe(1, "with nothing pending no timer wakes the database");

        _signal.Notify();
        (await WaitForPassAsync(_passes)).ShouldBeTrue("a signal wakes the dispatcher");
        _calls.ShouldBe(2);

        await dispatcher.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-NoIdleDb")]
    public async Task Loop_PendingMail_RunsTheNextPassWhenItIsDue_NotBefore()
    {
        _results.Enqueue(() => _now.AddMinutes(10));
        _results.Enqueue(() => null);
        var dispatcher = Dispatcher();

        await dispatcher.StartAsync(Ct);
        (await WaitForPassAsync(_passes)).ShouldBeTrue();

        _time.Advance(TimeSpan.FromMinutes(5));
        await Task.Delay(100, Ct);
        _calls.ShouldBe(1, "the pass named a due time ten minutes ahead");

        (await AdvanceUntilPassAsync(TimeSpan.FromMinutes(1))).ShouldBeTrue("the second pass runs once the due time is reached");
        _time.GetUtcNow().ShouldBeGreaterThanOrEqualTo(_now.AddMinutes(10));

        await dispatcher.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-NoIdleDb")]
    public async Task Loop_ASignalWakesItBeforeTheDueTime()
    {
        _results.Enqueue(() => _now.AddHours(1));
        _results.Enqueue(() => null);
        var dispatcher = Dispatcher();

        await dispatcher.StartAsync(Ct);
        (await WaitForPassAsync(_passes)).ShouldBeTrue();
        await Task.Delay(50, Ct);

        _signal.Notify();

        (await WaitForPassAsync(_passes)).ShouldBeTrue("a new mail does not wait for the old due time");
        _time.GetUtcNow().ShouldBe(_now);

        await dispatcher.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-NoIdleDb")]
    public async Task Loop_ARowThatIsDueAtOnce_StillWaitsTheMinimumGap_SoItCannotSpin()
    {
        _results.Enqueue(() => _now);
        _results.Enqueue(() => null);
        var dispatcher = Dispatcher();

        await dispatcher.StartAsync(Ct);
        (await WaitForPassAsync(_passes)).ShouldBeTrue();
        await Task.Delay(100, Ct);
        _calls.ShouldBe(1);

        (await AdvanceUntilPassAsync(TimeSpan.FromMilliseconds(500))).ShouldBeTrue();
        _time.GetUtcNow().ShouldBeGreaterThanOrEqualTo(_now + EmailDispatcher.MinimumGap);

        await dispatcher.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Loop_AFailingPass_IsLoggedByTypeOnly_RepeatedAfterTheFirstBackoffStep_AndTheLoopSurvives()
    {
        _results.Enqueue(() => throw new TimeoutException("server.database.windows.net secret author.private@example.org"));
        _results.Enqueue(() => null);
        var dispatcher = Dispatcher();

        await dispatcher.StartAsync(Ct);
        (await WaitForPassAsync(_passes)).ShouldBeTrue();
        _time.Advance(TimeSpan.FromSeconds(30));
        await Task.Delay(100, Ct);
        _calls.ShouldBe(1, "the retry comes after one minute, not at once");

        (await AdvanceUntilPassAsync(TimeSpan.FromSeconds(30))).ShouldBeTrue("the retry comes after the first backoff step, not never");

        var log = _logger.Collector.GetSnapshot().First(record => record.Id.Id == 8401);
        log.Message.ShouldContain("TimeoutException");
        log.Message.ShouldNotContain("windows.net");
        log.Message.ShouldNotContain("example.org");

        await dispatcher.StopAsync(Ct);
    }

    [Fact]
    public async Task Loop_Stop_EndsWithoutThrowing_WhetherItWaitsForASignalOrATimer()
    {
        _results.Enqueue(() => _now.AddHours(1));
        var timer = Dispatcher();
        await timer.StartAsync(Ct);
        (await WaitForPassAsync(_passes)).ShouldBeTrue();
        await timer.StopAsync(Ct);

        _results.Clear();
        _results.Enqueue(() => null);
        var idle = Dispatcher();
        await idle.StartAsync(Ct);
        (await WaitForPassAsync(_passes)).ShouldBeTrue();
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
        var dispatcher = new EmailDispatcher(scopes.Object, _signal, Options.Create(new EmailOptions()), _time, _logger);
        _results.Enqueue(() => null);

        await dispatcher.RunPassAsync(Ct);
        await dispatcher.RunPassAsync(Ct);

        _calls.ShouldBe(2);
        created.ShouldBe(2);
    }
}
