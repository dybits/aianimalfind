using System.Reflection;
using AIAnimalFind.Web.Hosting.ColdStart;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using Moq;

namespace AIAnimalFind.Web.UnitTests.ColdStart;

public sealed class TransientFailureTests
{
    [Theory]
    [InlineData(400, null, 0)]
    [InlineData(401, null, 0)]
    [InlineData(403, null, 0)]
    [InlineData(404, null, 0)]
    [InlineData(409, null, 0)]
    [InlineData(429, null, 0)]
    [InlineData(500, null, 0)]
    [InlineData(502, null, 1)]
    [InlineData(504, null, 1)]
    [InlineData(504, "upstream-unavailable", 1)]
    [InlineData(503, null, 1)]
    [InlineData(503, "database-unavailable", 1)]
    [InlineData(503, "upstream-unavailable", 2)]
    [InlineData(503, "auth-keys-unavailable", 2)]
    [InlineData(503, "role-check-unavailable", 0)]
    [InlineData(503, "email-unavailable", 0)]
    [InlineData(null, null, 0)]
    [Trait("AC", "FEAT-019/US-1/S6")]
    [Trait("AC", "FEAT-019/US-1/S7")]
    public void Classify_StatusAndCode_FollowsTheTable(int? status, string? code, int expected) =>
        TransientFailure.Classify(status, code, timedOut: false, connectionFailed: false).ShouldBe((FailureClass)expected);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [Trait("AC", "FEAT-019/US-1/S6")]
    public void Classify_TimeoutOrConnectionFailure_IsTransient(bool timedOut, bool connectionFailed) =>
        TransientFailure.Classify(null, null, timedOut, connectionFailed).ShouldBe(FailureClass.Transient);

    [Theory]
    [InlineData(2, false, true)]
    [InlineData(1, false, false)]
    [InlineData(1, true, true)]
    [InlineData(0, false, false)]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public void IsSafeToRepeat_OnlyWhenNothingReachedTheService(int failure, bool refused, bool expected) =>
        TransientFailure.IsSafeToRepeat((FailureClass)failure, refused).ShouldBe(expected);
}

public sealed class ColdStartGateTests
{
    private static (ColdStartGate Gate, Microsoft.Extensions.Time.Testing.FakeTimeProvider Time) Create()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        return (new ColdStartGate(time, Options.Create(new ColdStartOptions())), time);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public void Initial_StateIsUnknown() => Create().Gate.Current.ShouldBe(ColdStartState.Unknown);

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public void TryBeginWake_IsTrueOnce_ThenFalse()
    {
        var (gate, _) = Create();

        gate.TryBeginWake().ShouldBeTrue();
        gate.TryBeginWake().ShouldBeFalse();
        gate.Current.ShouldBe(ColdStartState.Waking);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public async Task TryBeginWake_FiftyParallelCallers_ExactlyOneWins()
    {
        var (gate, _) = Create();

        var results = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(gate.TryBeginWake, TestContext.Current.CancellationToken)));

        results.Count(won => won).ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public void CompleteWake_Success_IsReady_AndExpiresAfterWarmFor()
    {
        var (gate, time) = Create();
        gate.TryBeginWake();

        gate.CompleteWake(success: true);
        gate.Current.ShouldBe(ColdStartState.Ready);
        time.Advance(TimeSpan.FromSeconds(59));
        gate.Current.ShouldBe(ColdStartState.Ready);
        time.Advance(TimeSpan.FromSeconds(1));
        gate.Current.ShouldBe(ColdStartState.Unknown);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S6")]
    public void CompleteWake_Failure_IsFailed_AndExpiresAfterFailedFor()
    {
        var (gate, time) = Create();
        gate.TryBeginWake();

        gate.CompleteWake(success: false);
        gate.Current.ShouldBe(ColdStartState.Failed);
        gate.TryBeginWake().ShouldBeFalse();
        time.Advance(TimeSpan.FromSeconds(30));
        gate.Current.ShouldBe(ColdStartState.Unknown);
        gate.TryBeginWake().ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S5")]
    public void MarkSuspect_TurnsReadyIntoUnknown_ButLeavesOtherStates()
    {
        var (gate, _) = Create();
        gate.MarkReady();

        gate.MarkSuspect();
        gate.Current.ShouldBe(ColdStartState.Unknown);

        gate.TryBeginWake();
        gate.MarkSuspect();
        gate.Current.ShouldBe(ColdStartState.Waking);
    }
}

public sealed class ColdStartDeadlineTests
{
    [Fact]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public void Remaining_Shrinks_AndIsNeverNegative()
    {
        using var kit = new ColdStartTestKit();

        kit.Deadline.Remaining.ShouldBe(TimeSpan.FromSeconds(120));
        kit.Time.Advance(TimeSpan.FromSeconds(100));
        kit.Deadline.Remaining.ShouldBe(TimeSpan.FromSeconds(20));
        kit.Time.Advance(TimeSpan.FromSeconds(500));
        kit.Deadline.Remaining.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public void Token_CancelsAtTheBudget()
    {
        using var kit = new ColdStartTestKit();
        using var token = kit.Deadline.CreateToken(CancellationToken.None);

        kit.Time.Advance(TimeSpan.FromSeconds(119));
        token.Token.IsCancellationRequested.ShouldBeFalse();
        kit.Time.Advance(TimeSpan.FromSeconds(1));
        token.Token.IsCancellationRequested.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public void Token_CallerCancellationWins()
    {
        using var kit = new ColdStartTestKit();
        using var caller = new CancellationTokenSource();
        using var token = kit.Deadline.CreateToken(caller.Token);

        caller.Cancel();

        token.Token.IsCancellationRequested.ShouldBeTrue();
    }
}

public sealed class ColdStartWakerTests
{
    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public async Task EnsureStarted_ManyCalls_OneProbe_ThenReady_AndTheRecentAnswerIsDropped()
    {
        using var kit = new ColdStartTestKit();
        var loads = 0;
        _ = await kit.Recent.GetAsync(_ => { loads++; return Task.FromResult<IReadOnlyList<ListingSummaryWire>?>(null); }, TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);

        kit.Waker.EnsureStarted();
        kit.Waker.EnsureStarted();
        kit.Waker.EnsureStarted();
        await kit.Waker.LastRun;

        kit.Probe.Verify(m => m.WakeAsync(It.IsAny<CancellationToken>()), Times.Once);
        kit.Gate.Current.ShouldBe(ColdStartState.Ready);
        _ = await kit.Recent.GetAsync(_ => { loads++; return Task.FromResult<IReadOnlyList<ListingSummaryWire>?>([]); }, TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        loads.ShouldBe(2, "the failed answer stored before the wake must not hide the list afterwards");
    }

    [Fact]
    [Trait("AC", "FEAT-019/NFR-Privacy")]
    public async Task EnsureStarted_ProbeDoesNotInheritTheRequestContext_SoNoVisitorAddressIsForwarded()
    {
        using var kit = new ColdStartTestKit();
        var accessor = new Microsoft.AspNetCore.Http.HttpContextAccessor
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext(),
        };
        accessor.HttpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.9");
        Microsoft.AspNetCore.Http.HttpContext? seen = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        kit.Probe.Setup(m => m.WakeAsync(It.IsAny<CancellationToken>()))
            .Callback(() => seen = accessor.HttpContext)
            .ReturnsAsync(WakeOutcome.Ready);

        kit.Waker.EnsureStarted();
        await kit.Waker.LastRun;

        seen.ShouldBeNull("the AsyncLocal request context must not flow into the background probe");
        accessor.HttpContext.ShouldNotBeNull("the caller keeps its own context");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public async Task Run_Transient_WaitsRetryDelayThenAsksAgain()
    {
        using var kit = new ColdStartTestKit();
        var calls = 0;
        kit.Probe.Setup(m => m.WakeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => ++calls < 3 ? WakeOutcome.Transient : WakeOutcome.Ready);

        kit.Gate.TryBeginWake();
        await kit.RunAsync(Task.Run(async () => { await kit.Waker.RunAsync(); return 0; }, TestContext.Current.CancellationToken));

        calls.ShouldBe(3);
        kit.Gate.Current.ShouldBe(ColdStartState.Ready);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S6")]
    public async Task Run_NeverReady_GivesUpAtMaxWait_GateFailed()
    {
        using var kit = new ColdStartTestKit(probe: WakeOutcome.Transient);

        kit.Gate.TryBeginWake();
        await kit.RunAsync(Task.Run(async () => { await kit.Waker.RunAsync(); return 0; }, TestContext.Current.CancellationToken));

        kit.Gate.Current.ShouldBe(ColdStartState.Failed);
        kit.WakerLogger.Collector.GetSnapshot().ShouldContain(entry => entry.Id.Id == 7411 && entry.Message.Contains("timeout", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S6")]
    public async Task Run_RealFailure_EndsTheProbeAtOnce_GateFailed()
    {
        using var kit = new ColdStartTestKit(probe: WakeOutcome.Failed);

        kit.Gate.TryBeginWake();
        await kit.Waker.RunAsync();

        kit.Probe.Verify(m => m.WakeAsync(It.IsAny<CancellationToken>()), Times.Once);
        kit.Gate.Current.ShouldBe(ColdStartState.Failed);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S6")]
    public async Task Run_ProbeThrows_NoExceptionEscapes_GateFailed()
    {
        using var kit = new ColdStartTestKit();
        kit.Probe.Setup(m => m.WakeAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("boom"));

        kit.Gate.TryBeginWake();
        await Should.NotThrowAsync(kit.Waker.RunAsync);

        kit.Gate.Current.ShouldBe(ColdStartState.Failed);
        kit.WakerLogger.Collector.GetSnapshot().ShouldContain(entry => entry.Id.Id == 7411);
    }
}

public sealed class ColdStartOptionsTests
{
    [Fact]
    [Trait("AC", "FEAT-019/NFR-Config")]
    public void Defaults_AreTheApprovedOnes()
    {
        var options = new ColdStartOptions();

        options.NoticeAfter.ShouldBe(TimeSpan.FromSeconds(5));
        options.MaxWait.ShouldBe(TimeSpan.FromSeconds(120));
        options.WarmFor.ShouldBe(TimeSpan.FromSeconds(60));
        options.FailedFor.ShouldBe(TimeSpan.FromSeconds(30));
        options.RetryDelay.ShouldBe(TimeSpan.FromSeconds(3));
        new ColdStartOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
    }

    private static readonly (string Key, Action<ColdStartOptions> Break)[] _violations =
    [
        ("ColdStart:NoticeAfter", o => o.NoticeAfter = TimeSpan.Zero),
        ("ColdStart:NoticeAfter", o => o.NoticeAfter = TimeSpan.FromSeconds(31)),
        ("ColdStart:NoticeAfter", o => { o.MaxWait = TimeSpan.FromSeconds(30); o.NoticeAfter = TimeSpan.FromSeconds(30); }),
        ("ColdStart:MaxWait", o => o.MaxWait = TimeSpan.FromSeconds(29)),
        ("ColdStart:MaxWait", o => o.MaxWait = TimeSpan.FromSeconds(240)),
        ("ColdStart:WarmFor", o => o.WarmFor = TimeSpan.FromSeconds(9)),
        ("ColdStart:WarmFor", o => o.WarmFor = TimeSpan.FromMinutes(11)),
        ("ColdStart:FailedFor", o => o.FailedFor = TimeSpan.FromSeconds(4)),
        ("ColdStart:FailedFor", o => o.FailedFor = TimeSpan.FromSeconds(301)),
        ("ColdStart:RetryDelay", o => o.RetryDelay = TimeSpan.FromMilliseconds(500)),
        ("ColdStart:RetryDelay", o => o.RetryDelay = TimeSpan.FromSeconds(31)),
    ];

    public static TheoryData<int> ViolationIndexes => new(Enumerable.Range(0, _violations.Length));

    [Theory]
    [MemberData(nameof(ViolationIndexes))]
    [Trait("AC", "FEAT-019/NFR-Config")]
    public void Validator_RangeViolation_NamesOnlyItsKey(int index)
    {
        var (key, break_) = _violations[index];
        var options = new ColdStartOptions();
        break_(options);

        var result = new ColdStartOptionsValidator().Validate(null, options);

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldContain(failure => failure.StartsWith(key, StringComparison.Ordinal));
        result.Failures.ShouldAllBe(failure => !failure.Contains("00:", StringComparison.Ordinal));
    }
}

public sealed class ColdStartLogTests
{
    [Fact]
    [Trait("AC", "FEAT-019/NFR-NoPii")]
    public void EventIds_AreUnique_AndTheTemplatesHoldNoSensitivePlaceholder()
    {
        var messages = typeof(ColdStartLog)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Select(method => (Method: method, Attribute: method.GetCustomAttribute<Microsoft.Extensions.Logging.LoggerMessageAttribute>()))
            .Where(item => item.Attribute is not null)
            .ToList();

        messages.Select(item => item.Attribute!.EventId).Order().ShouldBe([7410, 7411, 7412]);
        foreach (var (_, attribute) in messages)
        {
            foreach (var word in new[] { "token", "password", "email", "address", "{Ip", "user" })
            {
                attribute!.Message!.ShouldNotContain(word, Case.Insensitive);
            }
        }
    }
}
