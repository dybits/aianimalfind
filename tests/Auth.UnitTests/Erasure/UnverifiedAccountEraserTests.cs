using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Roles;
using Auth.Infrastructure.UnverifiedRemoval;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using AuthLockoutOptions = Auth.Infrastructure.Identity.LockoutOptions;

namespace Auth.UnitTests.Erasure;

/// <summary>
/// The second entrance to the erasure (FEAT-040, ADR-0043, 02-architecture 2.3), with strict mocks: every race that a unit test can express, and the order of the
/// steps. The real lock, the update lock and the deadlock retry are manual checks (9.2).
/// </summary>
public sealed class UnverifiedAccountEraserTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000aa");
    private static readonly DateTimeOffset _now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private readonly List<string> _journal = [];
    private readonly FakeTimeProvider _time = new(_now);
    private readonly TestIdentity _identity = TestIdentity.Create();
    private readonly AuditHarness _audit = new();
    private readonly Mock<IAccountErasureStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IRoleMembershipRepository> _roles = new(MockBehavior.Strict);
    private readonly Mock<IMainErasureDelivery> _delivery = new(MockBehavior.Strict);
    private readonly Mock<IErasureDeliverySignal> _signal = new(MockBehavior.Strict);
    private readonly Mock<ILoginAttemptGate> _gate = new(MockBehavior.Strict);
    private int _commits;
    private int _rollbacks;

    public void Dispose()
    {
        _audit.Dispose();
        _identity.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static RemovalRow Row(
        bool confirmed = false, bool password = true, bool kept = false, DateTimeOffset? due = null, int logins = 0, params string[] roles) =>
        new(confirmed, password, kept, due ?? _now, logins, roles);

    private AccountDeletionService Service(
        UnverifiedRemovalMode? mode = UnverifiedRemovalMode.Remove, bool confirmationEnabled = false, ITransactionRunner? runner = null) => new(
        _identity.UserManager,
        _gate.Object,
        _identity.Detacher,
        _roles.Object,
        _store.Object,
        runner ?? Runner(),
        _delivery.Object,
        _signal.Object,
        Options.Create(new AuthLockoutOptions()),
        Options.Create(new DeletionConfirmationOptions { Enabled = confirmationEnabled }),
        _audit.Audit,
        _time,
        _audit.LoggerFactory.CreateLogger<AccountDeletionService>(),
        mode is null ? null : TestRemoval.With(mode.Value));

    private ITransactionRunner Runner()
    {
        var runner = new Mock<ITransactionRunner>(MockBehavior.Strict);
        runner.Setup(r => r.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> operation, CancellationToken token) =>
            {
                _journal.Add("begin");
                if (await operation(token))
                {
                    _commits++;
                    _journal.Add("commit");
                }
                else
                {
                    _rollbacks++;
                    _journal.Add("rollback");
                }
            });
        return runner.Object;
    }

    private void LockGranted(bool granted = true) =>
        _roles.Setup(r => r.AcquireRoleLockAsync(It.IsAny<CancellationToken>()))
            .Callback(() => _journal.Add("role-lock"))
            .ReturnsAsync(granted);

    private void RowIs(RemovalRow? row) =>
        _store.Setup(s => s.LoadForRemovalAsync(_user, It.IsAny<CancellationToken>()))
            .Callback(() => _journal.Add("load"))
            .ReturnsAsync(row);

    private void PendingAdded(bool added = true) =>
        _store.Setup(s => s.TryAddPendingForRemovalAsync(_user, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback(() => _journal.Add("add-pending"))
            .ReturnsAsync(added);

    private void DeleteTouches(int rows) =>
        _store.Setup(s => s.DeleteUnverifiedUserAsync(_user, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback(() => _journal.Add("delete"))
            .ReturnsAsync(rows);

    private void Delivers(bool delivered)
    {
        _delivery.Setup(d => d.TryDeliverAsync(_user, CancellationToken.None))
            .Callback(() => _journal.Add("deliver"))
            .ReturnsAsync(delivered);
        if (!delivered)
        {
            _signal.Setup(s => s.Notify());
        }
    }

    // --- the order ----------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S1")]
    public async Task ADueCandidate_IsErased_InTheOrderOfTheDesign_AndDeliveredOnlyAfterTheCommit()
    {
        LockGranted();
        RowIs(Row(roles: RoleNames.User));
        PendingAdded();
        DeleteTouches(1);
        Delivers(true);

        var outcome = await Service().EraseAsync(_user, Ct);

        outcome.ShouldBe(UnverifiedErasureOutcome.Erased);
        _journal.ShouldBe(["begin", "role-lock", "load", "add-pending", "delete", "commit", "deliver"]);
        _commits.ShouldBe(1);
        _rollbacks.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-2/S2")]
    public async Task NoConfirmationRowIsEverAdded_EvenWhenTheConfirmationMailIsEnabled()
    {
        LockGranted();
        RowIs(Row());
        PendingAdded();
        DeleteTouches(1);
        Delivers(true);

        await Service(confirmationEnabled: true).EraseAsync(_user, Ct);

        // The strict store has no setup for TryAddConfirmationAsync: a call would have thrown.
        _store.Verify(s => s.TryAddConfirmationAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.TryAddPendingAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.DeleteUserAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-2/S1")]
    public async Task TheRemovalUsesItsOwnPendingAndDeleteMethods_NeverThoseOfDeleteMyAccount()
    {
        LockGranted();
        RowIs(Row());
        PendingAdded();
        DeleteTouches(1);
        Delivers(true);

        await Service().EraseAsync(_user, Ct);

        _store.Verify(s => s.TryAddPendingForRemovalAsync(_user, _now, It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.DeleteUnverifiedUserAsync(_user, _now, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-2/S1")]
    public async Task Delivery_FailingMain_LeavesTheRowForTheRetrier_AndSignalsIt()
    {
        LockGranted();
        RowIs(Row());
        PendingAdded();
        DeleteTouches(1);
        Delivers(false);

        (await Service().EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.Erased);

        _signal.Verify(s => s.Notify(), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task Delivery_ThatThrows_IsStillErased_AndTheRetrierIsSignalled()
    {
        LockGranted();
        RowIs(Row());
        PendingAdded();
        DeleteTouches(1);
        _delivery.Setup(d => d.TryDeliverAsync(_user, CancellationToken.None)).ThrowsAsync(new InvalidOperationException("boom"));
        _signal.Setup(s => s.Notify());

        (await Service().EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.Erased);

        _signal.Verify(s => s.Notify(), Times.Once);
    }

    // --- races of 2.3 ---------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S3")]
    public async Task VerifiedBeforeTheRun_TheLockedRead_Keeps_NoPendingRowNoDelete()
    {
        LockGranted();
        RowIs(Row(confirmed: true));

        (await Service().EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.Changed);

        _journal.ShouldBe(["begin", "role-lock", "load", "rollback"]);
        _store.Verify(s => s.TryAddPendingForRemovalAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.DeleteUnverifiedUserAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S3")]
    public async Task VerifiedAfterTheQuestionToMain_BeforeTheLock_Keeps()
    {
        // Main said "unused" a moment ago; the person confirms the link; the eraser's own read is the one that counts.
        LockGranted();
        RowIs(Row(confirmed: true, roles: RoleNames.User));

        (await Service().EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.Changed);

        _delivery.Verify(d => d.TryDeliverAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S2")]
    public async Task AMomentThatIsLaterNow_Keeps()
    {
        LockGranted();
        RowIs(Row(due: _now + TimeSpan.FromTicks(1)));

        (await Service().EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.Changed);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S1")]
    public async Task AMomentExactlyNow_IsDue()
    {
        LockGranted();
        RowIs(Row(due: _now));
        PendingAdded();
        DeleteTouches(1);
        Delivers(true);

        (await Service().EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.Erased);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-5/S1")]
    public async Task ANullMoment_MeansNeverRemoved()
    {
        LockGranted();
        _store.Setup(s => s.LoadForRemovalAsync(_user, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RemovalRow(false, true, false, null, 0, []));

        (await Service().EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.Changed);
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S5")]
    [InlineData("staff", 0, false, true)]
    [InlineData("google", 1, false, true)]
    [InlineData("kept", 0, true, true)]
    [InlineData("no password", 0, false, false)]
    public async Task BecameStaffGotAGoogleLoginGotKeptOrLostThePassword_BetweenThePassAndTheLock_Keeps(string what, int logins, bool kept, bool password)
    {
        LockGranted();
        RowIs(Row(password: password, kept: kept, logins: logins, roles: what == "staff" ? [RoleNames.User, RoleNames.Moderator] : [RoleNames.User]));

        (await Service().EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.Changed, what);

        _store.Verify(s => s.DeleteUnverifiedUserAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S5")]
    public async Task AdminOnly_Keeps()
    {
        LockGranted();
        RowIs(Row(roles: RoleNames.Admin));

        (await Service().EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.Changed);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task OwnDeletionOrASecondReplicaWon_ThePendingRowExists_AlreadyGone_NoDelete()
    {
        LockGranted();
        RowIs(Row());
        PendingAdded(added: false);

        (await Service().EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.AlreadyGone);

        _store.Verify(s => s.DeleteUnverifiedUserAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _rollbacks.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task AMissingUserRow_IsAlreadyGone()
    {
        LockGranted();
        RowIs(null);

        (await Service().EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.AlreadyGone);

        _rollbacks.ShouldBe(1);
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S9")]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(-1)]
    public async Task ADeleteThatDoesNotTouchExactlyOneRow_RollsBack_AndKeeps(int rows)
    {
        LockGranted();
        RowIs(Row());
        PendingAdded();
        DeleteTouches(rows);

        (await Service().EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.Changed);

        _journal.ShouldBe(["begin", "role-lock", "load", "add-pending", "delete", "rollback"]);
        _commits.ShouldBe(0);
        _delivery.Verify(d => d.TryDeliverAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task ARoleLockThatIsNotGranted_IsBusy_AndNothingElseIsTouched()
    {
        LockGranted(granted: false);

        (await Service().EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.Busy);

        _journal.ShouldBe(["begin", "role-lock", "rollback"]);
        _store.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task ADeadlockRetry_RunsTheOperationAgainOnTheNewState_AndTheSecondRunSeesVerified()
    {
        LockGranted();
        var loads = 0;
        _store.Setup(s => s.LoadForRemovalAsync(_user, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => ++loads == 1 ? Row() : Row(confirmed: true));
        PendingAdded();
        _store.Setup(s => s.DeleteUnverifiedUserAsync(_user, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("deadlock victim"));
        var runner = new Mock<ITransactionRunner>(MockBehavior.Strict);
        runner.Setup(r => r.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> operation, CancellationToken token) =>
            {
                try
                {
                    await operation(token);
                }
                catch (InvalidOperationException)
                {
                    // The execution strategy retries the whole operation on a clean state.
                    await operation(token);
                }
            });

        (await Service(runner: runner.Object).EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.Changed);

        loads.ShouldBe(2);
        _delivery.Verify(d => d.TryDeliverAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S2")]
    public async Task EachAttempt_ReadsAFreshClock()
    {
        LockGranted();
        RowIs(Row(due: _now + TimeSpan.FromHours(1)));
        PendingAdded();
        DeleteTouches(1);
        Delivers(true);
        var attempts = 0;
        var runner = new Mock<ITransactionRunner>(MockBehavior.Strict);
        runner.Setup(r => r.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> operation, CancellationToken token) =>
            {
                attempts++;
                await operation(token);
                _time.Advance(TimeSpan.FromHours(2));
                await operation(token);
            });

        // First attempt: not due yet (kept). The clock moves on; the second attempt of the same call is due and erases.
        (await Service(runner: runner.Object).EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.Erased);

        attempts.ShouldBe(1);
    }

    // --- the switch -----------------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S7")]
    [InlineData(UnverifiedRemovalMode.Off)]
    [InlineData(UnverifiedRemovalMode.Announce)]
    public async Task WhenTheModeIsNotRemove_NothingIsTouched(UnverifiedRemovalMode mode)
    {
        (await Service(mode).EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.Changed);

        _store.VerifyNoOtherCalls();
        _roles.VerifyNoOtherCalls();
        _delivery.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S7")]
    public async Task WithoutOptionsObject_NothingIsTouched_ItMeansSwitchedOff()
    {
        (await Service(mode: null).EraseAsync(_user, Ct)).ShouldBe(UnverifiedErasureOutcome.Changed);

        _store.VerifyNoOtherCalls();
        _roles.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void TheEraserInterface_IsSeparateFromDeleteMyAccount()
    {
        typeof(IAccountDeletionService).IsAssignableTo(typeof(IUnverifiedAccountEraser)).ShouldBeFalse();
        typeof(IUnverifiedAccountEraser).IsAssignableTo(typeof(IAccountDeletionService)).ShouldBeFalse();
        typeof(IUnverifiedAccountEraser).GetMethods().Select(method => method.Name).ShouldBe(["EraseAsync"]);
        typeof(AccountDeletionService).IsAssignableTo(typeof(IUnverifiedAccountEraser)).ShouldBeTrue();
    }
}
