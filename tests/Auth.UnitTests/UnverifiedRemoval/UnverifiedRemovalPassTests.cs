using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.UnverifiedRemoval;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.UnverifiedRemoval;

/// <summary>
/// The steps of one removal run (FEAT-040, ADR-0043, 02-architecture 2.2) over strict mocks of every port. A wrong deletion is the worst outcome, so
/// most tests here are about keeping: every doubt, every unclear answer and every limit.
/// </summary>
public sealed class UnverifiedRemovalPassTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid _a = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid _b = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    private static readonly Guid _c = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000003");

    private readonly FakeTimeProvider _time = new(_now);
    private readonly Mock<IUnverifiedRemovalStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IMainRemovalCheck> _main = new(MockBehavior.Strict);
    private readonly Mock<IUnverifiedAccountEraser> _eraser = new(MockBehavior.Strict);
    private readonly AuditHarness _audit = new();
    private readonly FakeLogger<UnverifiedRemovalPass> _logger = new();
    private readonly List<string> _journal = [];
    private readonly MetricCollector<long> _removed;
    private readonly MetricCollector<long> _kept;
    private readonly MetricCollector<long> _failed;
    private readonly UnverifiedRemovalMetrics _metrics;
    private int _commits;
    private int _rollbacks;

    public UnverifiedRemovalPassTests()
    {
        _metrics = new UnverifiedRemovalMetrics(_audit.MeterFactory);
        _removed = _audit.Collect("auth.unverified_removal.removed");
        _kept = _audit.Collect("auth.unverified_removal.kept");
        _failed = _audit.Collect("auth.unverified_removal.failed");
    }

    public void Dispose() => _audit.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private UnverifiedRemovalPass Pass(UnverifiedRemovalMode mode = UnverifiedRemovalMode.Remove, int maxPerRun = 10, int stopAbove = 20, int days = 7)
    {
        var runner = new Mock<ITransactionRunner>(MockBehavior.Strict);
        runner.Setup(r => r.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> operation, CancellationToken token) =>
            {
                if (await operation(token))
                {
                    _commits++;
                }
                else
                {
                    _rollbacks++;
                }
            });

        return new UnverifiedRemovalPass(
            _store.Object, runner.Object, _main.Object, _eraser.Object, TestRemoval.With(mode, days, maxPerRun, stopAbove), _time, _metrics, _logger);
    }

    /// <summary>A quiet database: the clocks agree, the claim is free, nobody is a candidate. Tests override single members.</summary>
    private void Defaults(RunState? state = null, DateTimeOffset? databaseTime = null)
    {
        _store.Setup(s => s.GetDatabaseTimeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(databaseTime ?? _now);
        _store.Setup(s => s.LockRunStateAsync(It.IsAny<CancellationToken>())).ReturnsAsync(state ?? new RunState(null, null));
        _store.Setup(s => s.ShiftMomentsAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Callback((DateTimeOffset floor, CancellationToken _) => _journal.Add("shift:" + floor.ToString("O"))).Returns(Task.CompletedTask);
        _store.Setup(s => s.ClearStaffMomentsAsync(It.IsAny<CancellationToken>())).Callback(() => _journal.Add("clear-staff")).Returns(Task.CompletedTask);
        _store.Setup(s => s.SetRunAsync(It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback((DateTimeOffset last, DateTimeOffset next, CancellationToken _) => _journal.Add($"set-run:{last:O}:{next:O}")).Returns(Task.CompletedTask);
        _store.Setup(s => s.SetNextRunAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback((DateTimeOffset next, CancellationToken _) => _journal.Add($"set-next:{next:O}")).Returns(Task.CompletedTask);
        _store.Setup(s => s.ListWithoutMomentAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _store.Setup(s => s.CountDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(0);
        _store.Setup(s => s.ListDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
    }

    private void Candidates(params Guid[] withoutMoment) =>
        _store.Setup(s => s.ListWithoutMomentAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(withoutMoment);

    private void Due(int count, params Guid[] list)
    {
        _store.Setup(s => s.CountDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(count);
        _store.Setup(s => s.ListDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(list);
    }

    private void NoFreshLink(Guid id) =>
        _store.Setup(s => s.HasFreshLinkAsync(id, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

    private void MainSays(Guid id, RemovalCheckAnswer answer) =>
        _main.Setup(m => m.CheckAsync(id, It.IsAny<CancellationToken>())).Callback(() => _journal.Add("ask:" + id.ToString("N")[^1])).ReturnsAsync(answer);

    private void EraserSays(Guid id, UnverifiedErasureOutcome outcome) =>
        _eraser.Setup(e => e.EraseAsync(id, It.IsAny<CancellationToken>())).Callback(() => _journal.Add("erase:" + id.ToString("N")[^1])).ReturnsAsync(outcome);

    private async Task<T> DriveAsync<T>(Task<T> run, TimeSpan step)
    {
        // The fake clock moves only while the run waits: every move releases one pending delay of the pass.
        while (!run.IsCompleted)
        {
            await Task.Delay(5, Ct);
            _time.Advance(step);
        }

        return await run;
    }

    private IReadOnlyList<string> LogIds() => [.. _logger.Collector.GetSnapshot().Select(record => record.Id.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))];

    // --- step 1: the mode -----------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S7")]
    public async Task ModeOff_CallsNoPortAtAll()
    {
        var wait = await Pass(UnverifiedRemovalMode.Off).RunAsync(Ct);

        wait.ShouldBe(UnverifiedRemovalPass.RunInterval);
        _store.VerifyNoOtherCalls();
        _main.VerifyNoOtherCalls();
        _eraser.VerifyNoOtherCalls();
        _logger.Collector.Count.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S7")]
    public async Task ModeAnnounce_GivesMomentsAndCounts_ButNeverListsDueAccountsNorErases()
    {
        Defaults();
        Candidates(_a);
        MainSays(_a, RemovalCheckAnswer.Unused);
        _store.Setup(s => s.SetMomentAsync(_a, _now.AddDays(7), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _store.Setup(s => s.CountDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(3);

        await Pass(UnverifiedRemovalMode.Announce).RunAsync(Ct);

        _store.Verify(s => s.SetMomentAsync(_a, _now.AddDays(7), It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.CountDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.ListDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        _eraser.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S1")]
    public async Task ModeRemove_RunsAllSteps_AndRemovesADueAccountMainCallsUnused()
    {
        Defaults();
        Due(1, _a);
        NoFreshLink(_a);
        MainSays(_a, RemovalCheckAnswer.Unused);
        EraserSays(_a, UnverifiedErasureOutcome.Erased);

        var wait = await Pass().RunAsync(Ct);

        wait.ShouldBe(UnverifiedRemovalPass.RunInterval);
        _journal.ShouldBe([$"clear-staff", $"set-run:{_now:O}:{_now.AddHours(20):O}", "ask:1", "erase:1"]);
        _removed.GetMeasurementSnapshot().Single().Value.ShouldBe(1);
    }

    // --- step 2: the clocks ---------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S8")]
    [InlineData(299, true)]
    [InlineData(300, true)]
    [InlineData(301, false)]
    [InlineData(-299, true)]
    [InlineData(-300, true)]
    [InlineData(-301, false)]
    public async Task ClocksThatDifferByMoreThanFiveMinutes_EndTheRun_InBothDirections(int databaseAheadSeconds, bool runs)
    {
        Defaults(databaseTime: _now.AddSeconds(databaseAheadSeconds));

        var wait = await Pass().RunAsync(Ct);

        if (runs)
        {
            _store.Verify(s => s.LockRunStateAsync(It.IsAny<CancellationToken>()), Times.Once);
            LogIds().ShouldNotContain("3912");
        }
        else
        {
            wait.ShouldBe(UnverifiedRemovalPass.RetryInterval);
            _store.Verify(s => s.LockRunStateAsync(It.IsAny<CancellationToken>()), Times.Never);
            _store.Verify(s => s.CountDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
            LogIds().ShouldBe(["3912"]);
            _main.VerifyNoOtherCalls();
            _eraser.VerifyNoOtherCalls();
        }
    }

    // --- step 3: the claim ----------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public async Task ARunDueInTheFuture_EndsAtOnce_AndTheWorkerIsToldHowLongToWait()
    {
        Defaults(new RunState(_now.AddHours(-1), _now.AddHours(5)));

        var wait = await Pass().RunAsync(Ct);

        wait.ShouldBe(TimeSpan.FromHours(5));
        _store.Verify(s => s.SetRunAsync(It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.ListWithoutMomentAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.CountDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _main.VerifyNoOtherCalls();
        _eraser.VerifyNoOtherCalls();
        _rollbacks.ShouldBe(1);
        LogIds().ShouldBe(["3915"]);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public async Task ARunDueInOneSecond_WaitsAtLeastOneMinute_SoAFailingClaimCannotSpin()
    {
        Defaults(new RunState(null, _now.AddSeconds(1)));

        (await Pass().RunAsync(Ct)).ShouldBe(UnverifiedRemovalPass.MinimumWait);
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S8")]
    [InlineData(null)]
    [InlineData(-3600)]
    [InlineData(0)]
    public async Task ANullPastOrExactlyNowNextRun_Runs(int? nextRunSeconds)
    {
        Defaults(new RunState(null, nextRunSeconds is null ? null : _now.AddSeconds(nextRunSeconds.Value)));

        await Pass().RunAsync(Ct);

        _store.Verify(s => s.SetRunAsync(_now, _now.AddHours(20), It.IsAny<CancellationToken>()), Times.Once);
        _commits.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public async Task ARowThatIsMissing_RunsNothing()
    {
        Defaults();
        _store.Setup(s => s.LockRunStateAsync(It.IsAny<CancellationToken>())).ReturnsAsync((RunState?)null);

        (await Pass().RunAsync(Ct)).ShouldBe(UnverifiedRemovalPass.RetryInterval);

        _store.Verify(s => s.SetRunAsync(It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.ListWithoutMomentAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        _main.VerifyNoOtherCalls();
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S8")]
    [InlineData(null, false)]
    [InlineData(3600, false)]
    [InlineData(259200 - 1, false)]
    [InlineData(259200, false)]
    [InlineData(259200 + 1, true)]
    [InlineData(31_536_000, true)]
    public async Task AfterAPauseOfMoreThanThreeDays_NearMomentsMoveToTwoDaysFromNow_ExactlyThreeDaysDoesNot(int? pausedSeconds, bool shifts)
    {
        Defaults(new RunState(pausedSeconds is null ? null : _now.AddSeconds(-pausedSeconds.Value), null));

        await Pass().RunAsync(Ct);

        if (shifts)
        {
            _store.Verify(s => s.ShiftMomentsAsync(_now.AddDays(2), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            _store.Verify(s => s.ShiftMomentsAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public async Task TheClaim_ShiftsFirst_ThenClearsStaffMoments_ThenWritesTheRun_InOneTransaction()
    {
        Defaults(new RunState(_now.AddDays(-10), null));

        await Pass().RunAsync(Ct);

        _journal.Take(3).ShouldBe([$"shift:{_now.AddDays(2):O}", "clear-staff", $"set-run:{_now:O}:{_now.AddHours(20):O}"]);
        _commits.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public async Task TheShiftFloor_IsNeverBeforeNow_SoNoMomentCanMoveEarlierThanNow()
    {
        // The floor is now + 2 days and the statement only moves moments that are earlier than it: a moment later than the floor stays, an earlier one
        // moves to the floor, which is later than before. The SQL predicate is pinned in UnverifiedRemovalSqlTextTests.
        Defaults(new RunState(_now.AddDays(-4), null));

        await Pass().RunAsync(Ct);

        _store.Invocations.Where(i => i.Method.Name == nameof(IUnverifiedRemovalStore.ShiftMomentsAsync)).Select(i => (DateTimeOffset)i.Arguments[0])
            .ShouldAllBe(floor => floor > _now);
    }

    // --- step 4: give a moment ------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-040/US-5/S1")]
    public async Task OnlyFiftyCandidatesAreLookedAt_EvenIfTheStoreReturnsMore_OldestFirst()
    {
        Defaults();
        var many = Enumerable.Range(1, 51).Select(number => new Guid($"bbbbbbbb-0000-0000-0000-{number:D12}")).ToArray();
        Candidates(many);
        _main.Setup(m => m.CheckAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(RemovalCheckAnswer.Unused);
        _store.Setup(s => s.SetMomentAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Pass().RunAsync(Ct);

        _store.Verify(s => s.ListWithoutMomentAsync(50, It.IsAny<CancellationToken>()), Times.Once);
        _main.Verify(m => m.CheckAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Exactly(50));
        _main.Verify(m => m.CheckAsync(many[50], It.IsAny<CancellationToken>()), Times.Never);
        _store.Invocations.Where(i => i.Method.Name == nameof(IUnverifiedRemovalStore.SetMomentAsync)).Select(i => (Guid)i.Arguments[0]).ShouldBe(many.Take(50));
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-5/S1")]
    public async Task Unused_GivesTheMomentNowPlusThePeriodOfToday()
    {
        Defaults();
        Candidates(_a);
        MainSays(_a, RemovalCheckAnswer.Unused);
        _store.Setup(s => s.SetMomentAsync(_a, _now.AddDays(5), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Pass(days: 5).RunAsync(Ct);

        _store.Verify(s => s.SetMomentAsync(_a, _now.AddDays(5), It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.MarkKeptAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S6")]
    [InlineData(RemovalKeepReason.Listing, "listing")]
    [InlineData(RemovalKeepReason.ContactRequest, "contact_request")]
    [InlineData(RemovalKeepReason.VerifiedInMain, "verified_in_main")]
    public async Task Keep_MarksTheAccountAsKept_AndCountsItWithItsReason(RemovalKeepReason reason, string tag)
    {
        Defaults();
        Candidates(_a);
        MainSays(_a, RemovalCheckAnswer.Keep(reason));
        _store.Setup(s => s.MarkKeptAsync(_a, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        await Pass().RunAsync(Ct);

        _store.Verify(s => s.MarkKeptAsync(_a, It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.SetMomentAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _kept.GetMeasurementSnapshot().Single().Tags["reason"].ShouldBe(tag);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task ALaterUnclearAnswer_LeavesThatAccountAlone_AndTheRunGoesOn()
    {
        Defaults();
        Candidates(_a, _b, _c);
        MainSays(_a, RemovalCheckAnswer.Unused);
        MainSays(_b, RemovalCheckAnswer.Unclear);
        MainSays(_c, RemovalCheckAnswer.Unused);
        _store.Setup(s => s.SetMomentAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Pass().RunAsync(Ct);

        _main.Verify(m => m.CheckAsync(_b, It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.SetMomentAsync(_b, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.MarkKeptAsync(_b, It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.SetMomentAsync(_c, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
        _kept.GetMeasurementSnapshot().Single().Tags["reason"].ShouldBe("unclear");
    }

    // --- Main asleep ----------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public async Task TheFirstQuestionIsTriedThreeTimesTwentySecondsApart_ThenTheRunEndsAndNobodyIsRemoved()
    {
        Defaults();
        Candidates(_a, _b);
        var asks = 0;
        _main.Setup(m => m.CheckAsync(_a, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            asks++;
            return RemovalCheckAnswer.Unclear;
        });

        var wait = await DriveAsync(Pass().RunAsync(Ct), TimeSpan.FromSeconds(20));

        asks.ShouldBe(3);
        wait.ShouldBe(TimeSpan.FromHours(1));
        _store.Verify(s => s.SetNextRunAsync(It.Is<DateTimeOffset>(next => next > _now.AddMinutes(59)), It.IsAny<CancellationToken>()), Times.Once);
        _main.Verify(m => m.CheckAsync(_b, It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.CountDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _eraser.VerifyNoOtherCalls();
        LogIds().ShouldBe(["3914", "3911"]);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public async Task ASuccessOnTheSecondTry_Continues_AndLaterAccountsGetOneTryEach()
    {
        Defaults();
        Candidates(_a, _b);
        var first = 0;
        _main.Setup(m => m.CheckAsync(_a, It.IsAny<CancellationToken>())).ReturnsAsync(() => ++first == 1 ? RemovalCheckAnswer.Unclear : RemovalCheckAnswer.Unused);
        _main.Setup(m => m.CheckAsync(_b, It.IsAny<CancellationToken>())).ReturnsAsync(RemovalCheckAnswer.Unclear);
        _store.Setup(s => s.SetMomentAsync(_a, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var wait = await DriveAsync(Pass().RunAsync(Ct), TimeSpan.FromSeconds(20));

        first.ShouldBe(2);
        _main.Verify(m => m.CheckAsync(_b, It.IsAny<CancellationToken>()), Times.Once);
        wait.ShouldBe(UnverifiedRemovalPass.RunInterval);
        _store.Verify(s => s.SetNextRunAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public async Task AFirstQuestionOfTheRemoveStep_GetsTheThreeTriesToo_WhenNoCandidateNeededOne()
    {
        Defaults();
        Due(1, _a);
        NoFreshLink(_a);
        var asks = 0;
        _main.Setup(m => m.CheckAsync(_a, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            asks++;
            return RemovalCheckAnswer.Unclear;
        });

        var wait = await DriveAsync(Pass().RunAsync(Ct), TimeSpan.FromSeconds(20));

        asks.ShouldBe(3);
        wait.ShouldBe(TimeSpan.FromHours(1));
        _eraser.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public async Task AfterFourMinutesTheRunEnds_TheRestWaitForTheNextRun()
    {
        Defaults();
        Candidates(_a, _b, _c);
        _main.Setup(m => m.CheckAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback(() => _time.Advance(TimeSpan.FromMinutes(2)))
            .ReturnsAsync(RemovalCheckAnswer.Unused);
        _store.Setup(s => s.SetMomentAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Pass().RunAsync(Ct);

        _main.Verify(m => m.CheckAsync(_a, It.IsAny<CancellationToken>()), Times.Once);
        _main.Verify(m => m.CheckAsync(_b, It.IsAny<CancellationToken>()), Times.Once);
        _main.Verify(m => m.CheckAsync(_c, It.IsAny<CancellationToken>()), Times.Never);
    }

    // --- step 5: the count ----------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task AsManyDueAsTheLimit_Continues()
    {
        Defaults();
        Due(20, _a);
        NoFreshLink(_a);
        MainSays(_a, RemovalCheckAnswer.Unused);
        EraserSays(_a, UnverifiedErasureOutcome.Erased);

        await Pass(stopAbove: 20).RunAsync(Ct);

        _eraser.Verify(e => e.EraseAsync(_a, It.IsAny<CancellationToken>()), Times.Once);
        LogIds().ShouldNotContain("3913");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task OneMoreDueThanTheLimit_LogsAnError_AndRemovesNobody_NorAsksMainAboutRemoval()
    {
        Defaults();
        Due(21, _a, _b);

        await Pass(stopAbove: 20).RunAsync(Ct);

        LogIds().ShouldBe(["3913", "3911"]);
        _logger.Collector.GetSnapshot()[0].Level.ShouldBe(Microsoft.Extensions.Logging.LogLevel.Error);
        _store.Verify(s => s.ListDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        _main.VerifyNoOtherCalls();
        _eraser.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-6/S1")]
    public async Task TheDueGauge_HoldsTheCountOfTheLastRun()
    {
        Defaults();
        Due(21);
        using var gauge = new MetricCollector<int>(_audit.MeterFactory, AuthMetrics.MeterName, "auth.unverified_removal.due");

        await Pass(stopAbove: 20).RunAsync(Ct);

        gauge.RecordObservableInstruments();
        gauge.LastMeasurement!.Value.ShouldBe(21);
    }

    // --- step 6: remove -------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task AtMostMaxPerRunAccountsAreListed_OldestMomentFirst()
    {
        Defaults();
        Due(3, _a, _b, _c);
        foreach (var id in new[] { _a, _b, _c })
        {
            NoFreshLink(id);
            MainSays(id, RemovalCheckAnswer.Unused);
            EraserSays(id, UnverifiedErasureOutcome.Erased);
        }

        await Pass(maxPerRun: 2).RunAsync(Ct);

        _store.Verify(s => s.ListDueAsync(It.IsAny<DateTimeOffset>(), 2, It.IsAny<CancellationToken>()), Times.Once);
        _journal.Where(entry => entry.StartsWith("erase", StringComparison.Ordinal)).ShouldBe(["erase:1", "erase:2"]);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S3")]
    public async Task ALinkIssuedInTheLastHour_SkipsTheAccount_BeforeMainIsAsked_AndTheMomentIsUntouched()
    {
        Defaults();
        Due(1, _a);
        _store.Setup(s => s.HasFreshLinkAsync(_a, _now.AddHours(-1), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Pass().RunAsync(Ct);

        _main.VerifyNoOtherCalls();
        _eraser.VerifyNoOtherCalls();
        _store.Verify(s => s.HasFreshLinkAsync(_a, _now.AddHours(-1), It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.MarkKeptAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _kept.GetMeasurementSnapshot().Single().Tags["reason"].ShouldBe("fresh_link");
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S6")]
    [InlineData(RemovalKeepReason.Listing)]
    [InlineData(RemovalKeepReason.ContactRequest)]
    [InlineData(RemovalKeepReason.VerifiedInMain)]
    public async Task EveryKeepAnswerOfMain_KeepsTheDueAccount_AndMarksIt(RemovalKeepReason reason)
    {
        Defaults();
        Due(1, _a);
        NoFreshLink(_a);
        MainSays(_a, RemovalCheckAnswer.Keep(reason));
        _store.Setup(s => s.MarkKeptAsync(_a, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        await Pass().RunAsync(Ct);

        _eraser.VerifyNoOtherCalls();
        _store.Verify(s => s.MarkKeptAsync(_a, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task AnUnclearAnswerForALaterDueAccount_KeepsIt_AndTheNextOneFollows()
    {
        Defaults();
        Due(2, _a, _b);
        NoFreshLink(_a);
        NoFreshLink(_b);
        MainSays(_a, RemovalCheckAnswer.Unused);
        MainSays(_b, RemovalCheckAnswer.Unclear);
        EraserSays(_a, UnverifiedErasureOutcome.Erased);

        await Pass().RunAsync(Ct);

        _eraser.Verify(e => e.EraseAsync(_b, It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.MarkKeptAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task EachEraserOutcome_IsCounted_AndTheNextAccountFollows()
    {
        Defaults();
        Due(4, _a, _b, _c, new Guid("aaaaaaaa-0000-0000-0000-000000000004"));
        var fourth = new Guid("aaaaaaaa-0000-0000-0000-000000000004");
        foreach (var id in new[] { _a, _b, _c, fourth })
        {
            NoFreshLink(id);
            MainSays(id, RemovalCheckAnswer.Unused);
        }

        EraserSays(_a, UnverifiedErasureOutcome.Erased);
        EraserSays(_b, UnverifiedErasureOutcome.Changed);
        EraserSays(_c, UnverifiedErasureOutcome.AlreadyGone);
        EraserSays(fourth, UnverifiedErasureOutcome.Busy);

        await Pass().RunAsync(Ct);

        _removed.GetMeasurementSnapshot().Single().Value.ShouldBe(1);
        _kept.GetMeasurementSnapshot().Select(m => (string)m.Tags["reason"]!).ShouldBe(["changed", "already_gone", "busy"]);
        _failed.GetMeasurementSnapshot().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task AnEraserThatThrows_IsCountedAsFailed_LogsTheTypeOnly_AndTheNextAccountFollows()
    {
        Defaults();
        Due(2, _a, _b);
        NoFreshLink(_a);
        NoFreshLink(_b);
        MainSays(_a, RemovalCheckAnswer.Unused);
        MainSays(_b, RemovalCheckAnswer.Unused);
        _eraser.Setup(e => e.EraseAsync(_a, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("secret.person@example.test " + _a));
        EraserSays(_b, UnverifiedErasureOutcome.Erased);

        await Pass().RunAsync(Ct);

        _failed.GetMeasurementSnapshot().Single().Value.ShouldBe(1);
        _removed.GetMeasurementSnapshot().Single().Value.ShouldBe(1);
        var failure = _logger.Collector.GetSnapshot().Single(record => record.Id.Id == 3917);
        failure.Message.ShouldContain("InvalidOperationException");
        failure.Message.ShouldNotContain("secret.person");
        failure.Message.ShouldNotContain(_a.ToString());
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task ACancellationOfTheHost_IsNeverKeep_ItPropagates()
    {
        Defaults();
        Due(1, _a);
        NoFreshLink(_a);
        MainSays(_a, RemovalCheckAnswer.Unused);
        using var source = new CancellationTokenSource();
        _eraser.Setup(e => e.EraseAsync(_a, It.IsAny<CancellationToken>())).Returns(async () =>
        {
            await source.CancelAsync();
            throw new OperationCanceledException(source.Token);
        });

        await Should.ThrowAsync<OperationCanceledException>(() => Pass().RunAsync(source.Token));

        _failed.GetMeasurementSnapshot().ShouldBeEmpty();
    }

    // --- step 7: the log ------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-040/US-6/S1")]
    public async Task OneLine_HoldsTheCounts_NoAddressNoId()
    {
        Defaults();
        Candidates(_a);
        MainSays(_a, RemovalCheckAnswer.Keep(RemovalKeepReason.Listing));
        _store.Setup(s => s.MarkKeptAsync(_a, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        await Pass().RunAsync(Ct);

        var line = _logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        line.Id.Id.ShouldBe(3911);
        line.Message.ShouldContain("KeptListing=1");
        line.Message.ShouldContain("Mode=Remove");
        line.Message.ShouldNotContain(_a.ToString());
        line.Message.ShouldNotContain("@");
    }
}
