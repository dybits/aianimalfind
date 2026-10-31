using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Roles;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using AuthLockoutOptions = Auth.Infrastructure.Identity.LockoutOptions;

namespace Auth.UnitTests.Erasure;

/// <summary>The order and the outcomes of the account deletion (FEAT-010 US-1, US-3). Real UserManager, strict mocks for the security collaborators.</summary>
public sealed class AccountDeletionServiceTests : IDisposable
{
    private const string Password = "correct horse battery staple 1";

    private readonly List<string> _journal = [];
    private readonly TestIdentity _identity;
    private readonly FakeTimeProvider _time;
    private readonly Mock<ILoginAttemptGate> _gate = new(MockBehavior.Strict);
    private readonly Mock<IMainErasureDelivery> _delivery = new(MockBehavior.Strict);
    private readonly Mock<IErasureDeliverySignal> _signal = new(MockBehavior.Strict);
    private readonly InMemoryAccountErasureStore _store;
    private readonly InMemoryRoleMembershipRepository _roles;
    private readonly RecordingTransactionRunner _transactions = new();
    private readonly AuditHarness _audit = new();
    private readonly DeletionConfirmationOptions _confirmation = new();

    public AccountDeletionServiceTests()
    {
        _time = new FakeTimeProvider(new DateTimeOffset(DateTimeOffset.UtcNow.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero));
        _identity = TestIdentity.Create(timeProvider: _time);
        _store = new InMemoryAccountErasureStore(_identity.UserManager, _journal);
        _roles = new InMemoryRoleMembershipRepository(_identity.UserManager, _identity.Store);
    }

    public void Dispose()
    {
        _audit.Dispose();
        _identity.Dispose();
    }

    private AccountDeletionService Service(IRoleMembershipRepository? roles = null) => new(
        _identity.UserManager,
        _gate.Object,
        _identity.Detacher,
        roles ?? _roles,
        _store,
        _transactions,
        _delivery.Object,
        _signal.Object,
        Options.Create(new AuthLockoutOptions()),
        Options.Create(_confirmation),
        _audit.Audit,
        _time,
        _audit.LoggerFactory.CreateLogger<AccountDeletionService>());

    private void GateGrants(bool clearSucceeds = true)
    {
        var reservation = (Guid id) => new AttemptReservation(id, true, false, null);
        _gate.Setup(g => g.TryReserveAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback(() => _journal.Add("reserve"))
            .ReturnsAsync((Guid id, DateTimeOffset _, CancellationToken _) => reservation(id));
        _gate.Setup(g => g.TryClearAsync(It.IsAny<AttemptReservation>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback(() => _journal.Add("clear"))
            .ReturnsAsync(clearSucceeds);
    }

    private void DeliveryAnswers(bool delivered)
    {
        _delivery.Setup(d => d.TryDeliverAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback(() => _journal.Add("deliver"))
            .ReturnsAsync(delivered);
        if (!delivered)
        {
            _signal.Setup(s => s.Notify());
        }
    }

    private async Task<AppUser> GoogleOnlyAsync(string email, string role = RoleNames.User)
    {
        var user = new AppUser { UserName = email, Email = email, CreatedAt = DateTimeOffset.UtcNow };
        (await _identity.UserManager.CreateAsync(user)).Succeeded.ShouldBeTrue();
        (await _identity.UserManager.AddToRoleAsync(user, role)).Succeeded.ShouldBeTrue();
        return user;
    }

    private async Task<bool> UserExistsAsync(Guid id) => await _identity.UserManager.FindByIdAsync(id.ToString("D")) is not null;

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public async Task Delete_PasswordUser_ReservesBeforeCheckClearsOnSuccessThenCommitsThenDelivers()
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);
        GateGrants();
        DeliveryAnswers(delivered: true);

        var outcome = await Service().DeleteAsync(user.Id, Password, null, TestContext.Current.CancellationToken);

        var deleted = outcome.ShouldBeOfType<AccountDeletionOutcome.Deleted>();
        deleted.DataErasure.ShouldBe(DataErasureState.Completed);
        deleted.Method.ShouldBe(ReauthenticationMethod.Password);
        deleted.WasAdmin.ShouldBeFalse();
        deleted.DeletedAt.ShouldBe(_time.GetUtcNow());
        _journal.ShouldBe(["reserve", "clear", "add-pending", "add-confirmation", "delete-user", "deliver"], "delivery happens after the commit only");
        _transactions.Commits.ShouldBe(1);
        _store.Rows.ShouldContainKey(user.Id);
        _store.Rows[user.Id].MainErasedAt.ShouldBeNull("the delivery component marks the row, not the service");
        (await UserExistsAsync(user.Id)).ShouldBeFalse();
        _signal.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public async Task Delete_DeliversWithTheUserIdAndNotWithTheRequestToken()
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);
        GateGrants();
        using var cts = new CancellationTokenSource();
        _delivery.Setup(d => d.TryDeliverAsync(user.Id, CancellationToken.None)).ReturnsAsync(true);

        var outcome = await Service().DeleteAsync(user.Id, Password, null, cts.Token);

        outcome.ShouldBeOfType<AccountDeletionOutcome.Deleted>();
        _delivery.Verify(d => d.TryDeliverAsync(user.Id, CancellationToken.None), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Delete_WrongPassword_FailsOnThePasswordFieldAndChangesNothing()
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);
        GateGrants();

        var outcome = await Service().DeleteAsync(user.Id, "not the password at all 9", null, TestContext.Current.CancellationToken);

        outcome.ShouldBe(new AccountDeletionOutcome.ReauthenticationFailed(ReauthenticationMethod.Password));
        _gate.Verify(g => g.TryClearAsync(It.IsAny<AttemptReservation>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _journal.ShouldBe(["reserve"]);
        _transactions.Commits.ShouldBe(0);
        _store.Rows.ShouldBeEmpty();
        (await UserExistsAsync(user.Id)).ShouldBeTrue();
        _delivery.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Delete_GateRefusesTheAttempt_IsLockedWithTheConfiguredDurationAndNoPasswordIsChecked()
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);
        _gate.Setup(g => g.TryReserveAsync(user.Id, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AttemptReservation.Refused(user.Id));

        var outcome = await Service().DeleteAsync(user.Id, Password, null, TestContext.Current.CancellationToken);

        outcome.ShouldBe(new AccountDeletionOutcome.Locked(TimeSpan.FromMinutes(15)));
        _store.Rows.ShouldBeEmpty();
        (await UserExistsAsync(user.Id)).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Delete_AccountAlreadyLocked_ReportsTheRemainingTimeAndSpendsNoAttempt()
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);
        user.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);
        (await _identity.UserManager.UpdateAsync(user)).Succeeded.ShouldBeTrue();
        var outcome = await Service().DeleteAsync(user.Id, Password, null, TestContext.Current.CancellationToken);

        var locked = outcome.ShouldBeOfType<AccountDeletionOutcome.Locked>();
        locked.RetryAfter.ShouldBeGreaterThan(TimeSpan.FromMinutes(9));
        locked.RetryAfter.ShouldBeLessThanOrEqualTo(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(5));
        _gate.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Delete_CorrectPasswordButTheAccountWasLockedMeanwhile_IsLocked()
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);
        GateGrants(clearSucceeds: false);

        var outcome = await Service().DeleteAsync(user.Id, Password, null, TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.Locked>();
        _transactions.Commits.ShouldBe(0);
        (await UserExistsAsync(user.Id)).ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Delete_PasswordAccountWithoutAPassword_FailsWithoutSpendingAnAttempt(string? password)
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);

        var outcome = await Service().DeleteAsync(user.Id, password, "DELETE", TestContext.Current.CancellationToken);

        outcome.ShouldBe(new AccountDeletionOutcome.ReauthenticationFailed(ReauthenticationMethod.Password));
        _gate.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Delete_PasswordAccountThatSendsBothFields_IsRefusedWithoutSpendingAnAttempt()
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);

        var outcome = await Service().DeleteAsync(user.Id, Password, "DELETE", TestContext.Current.CancellationToken);

        outcome.ShouldBe(new AccountDeletionOutcome.ReauthenticationFailed(ReauthenticationMethod.Password));
        _gate.VerifyNoOtherCalls();
        (await UserExistsAsync(user.Id)).ShouldBeTrue();
    }

    [Theory]
    [InlineData("DELETE")]
    [InlineData("  DELETE  ")]
    [Trait("AC", "FEAT-010/US-1/S2")]
    public async Task Delete_GoogleOnlyAccountTypesDelete_IsDeletedWithoutTouchingTheLoginGate(string word)
    {
        var user = await GoogleOnlyAsync("gina@gmail.com");
        DeliveryAnswers(delivered: true);

        var outcome = await Service().DeleteAsync(user.Id, null, word, TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.Deleted>().Method.ShouldBe(ReauthenticationMethod.ConfirmationWord);
        _gate.VerifyNoOtherCalls();
        (await UserExistsAsync(user.Id)).ShouldBeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("delete")]
    [InlineData("Delete")]
    [InlineData("DELETE ME")]
    [InlineData("DELETE​")]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Delete_GoogleOnlyAccountTypesAnythingElse_FailsOnTheConfirmationField(string? word)
    {
        var user = await GoogleOnlyAsync("gina@gmail.com");

        var outcome = await Service().DeleteAsync(user.Id, null, word, TestContext.Current.CancellationToken);

        outcome.ShouldBe(new AccountDeletionOutcome.ReauthenticationFailed(ReauthenticationMethod.ConfirmationWord));
        (await UserExistsAsync(user.Id)).ShouldBeTrue();
        _store.Rows.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Delete_GoogleOnlyAccountSendsAPassword_IsTheSameFailureAsAWrongWord()
    {
        var user = await GoogleOnlyAsync("gina@gmail.com");

        var outcome = await Service().DeleteAsync(user.Id, "anything", "DELETE", TestContext.Current.CancellationToken);

        outcome.ShouldBe(new AccountDeletionOutcome.ReauthenticationFailed(ReauthenticationMethod.ConfirmationWord));
        _gate.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-3/S1")]
    public async Task Delete_LastAdmin_IsRefusedBeforeAnythingIsConsumed()
    {
        var admin = await _identity.AddUserAsync("root@example.com", Password, RoleNames.Admin);

        var outcome = await Service().DeleteAsync(admin.Id, Password, null, TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.LastAdmin>();
        _gate.VerifyNoOtherCalls();
        _roles.LockRequests.ShouldBe(0);
        _transactions.Commits.ShouldBe(0);
        (await UserExistsAsync(admin.Id)).ShouldBeTrue();
        _delivery.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-3/S2")]
    public async Task Delete_AdminWithAnotherAdmin_Proceeds()
    {
        var admin = await _identity.AddUserAsync("root@example.com", Password, RoleNames.Admin);
        await _identity.AddUserAsync("second@example.com", Password, RoleNames.Admin);
        GateGrants();
        DeliveryAnswers(delivered: true);

        var outcome = await Service().DeleteAsync(admin.Id, Password, null, TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.Deleted>().WasAdmin.ShouldBeTrue();
        (await UserExistsAsync(admin.Id)).ShouldBeFalse();
        _roles.LockRequests.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-3/S3")]
    public async Task Delete_TwoAdminsAndTheOtherOneWinsTheRace_IsRefusedAsLastAdminUnderTheLock()
    {
        var admin = await _identity.AddUserAsync("root@example.com", Password, RoleNames.Admin);
        GateGrants();
        var roles = new Mock<IRoleMembershipRepository>(MockBehavior.Strict);
        roles.Setup(r => r.GetRolesAsync(admin.Id, It.IsAny<CancellationToken>())).ReturnsAsync([RoleNames.User, RoleNames.Admin]);
        // Before the lock two Admins exist; once the lock is held the other Admin has already deleted themselves.
        roles.SetupSequence(r => r.CountUsersInRoleAsync(RoleNames.Admin, It.IsAny<CancellationToken>())).ReturnsAsync(2).ReturnsAsync(1);
        roles.Setup(r => r.AcquireRoleLockAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        roles.Setup(r => r.FindMemberAsync(admin.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new RoleMember(admin.Id, admin.Email));

        var outcome = await Service(roles.Object).DeleteAsync(admin.Id, Password, null, TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.LastAdmin>();
        _transactions.Rollbacks.ShouldBe(1);
        _store.Rows.ShouldBeEmpty();
        (await UserExistsAsync(admin.Id)).ShouldBeTrue();
        _delivery.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-3/S5")]
    public async Task Delete_TheSecondAdminCannotFollowTheFirst_SoTheAdminCountNeverReachesZeroAndTheBootstrapStaysOff()
    {
        var first = await _identity.AddUserAsync("root@example.com", Password, RoleNames.Admin);
        var second = await _identity.AddUserAsync("second@example.com", Password, RoleNames.Admin);
        GateGrants();
        DeliveryAnswers(delivered: true);

        var firstOutcome = await Service().DeleteAsync(first.Id, Password, null, TestContext.Current.CancellationToken);
        var secondOutcome = await Service().DeleteAsync(second.Id, Password, null, TestContext.Current.CancellationToken);

        firstOutcome.ShouldBeOfType<AccountDeletionOutcome.Deleted>();
        secondOutcome.ShouldBeOfType<AccountDeletionOutcome.LastAdmin>();
        (await _roles.CountUsersInRoleAsync(RoleNames.Admin, TestContext.Current.CancellationToken)).ShouldBe(1, "the bootstrap needs zero Admins and can never be re-armed by a deletion");
    }

    [Theory]
    [InlineData(RoleNames.Moderator)]
    [InlineData(RoleNames.User)]
    [Trait("AC", "FEAT-010/US-3/S4")]
    public async Task Delete_ModeratorAndPlainUser_AreNotRestricted(string role)
    {
        var user = await _identity.AddUserAsync("mo@example.com", Password, role);
        GateGrants();
        DeliveryAnswers(delivered: true);

        var outcome = await Service().DeleteAsync(user.Id, Password, null, TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.Deleted>().WasAdmin.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public async Task Delete_RoleLockTimesOut_ChangesNothingAndDoesNotDeliver()
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);
        GateGrants();
        _roles.LockAvailable = false;

        var outcome = await Service().DeleteAsync(user.Id, Password, null, TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.LockTimeout>();
        _transactions.Rollbacks.ShouldBe(1);
        _store.Rows.ShouldBeEmpty();
        (await UserExistsAsync(user.Id)).ShouldBeTrue();
        _delivery.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public async Task Delete_UserIsGoneButAnErasureRowExists_IsAlreadyDeleted()
    {
        var id = Guid.NewGuid();
        _store.Seed(UserErasure.Pending(id, _time.GetUtcNow()));

        var outcome = await Service().DeleteAsync(id, Password, null, TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.AlreadyDeleted>();
        _gate.VerifyNoOtherCalls();
        _delivery.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S6")]
    public async Task Delete_UserIsGoneAndNoErasureRowExists_IsUnauthorized()
    {
        var outcome = await Service().DeleteAsync(Guid.NewGuid(), Password, null, TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.Unauthorized>();
        _gate.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public async Task Delete_ParallelRequestWonThePrimaryKey_IsAlreadyDeletedAndRolledBack()
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);
        GateGrants();
        _store.PrimaryKeyTaken = true;

        var outcome = await Service().DeleteAsync(user.Id, Password, null, TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.AlreadyDeleted>();
        _transactions.Rollbacks.ShouldBe(1);
        _journal.ShouldNotContain("delete-user");
        _delivery.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public async Task Delete_UserDisappearsBetweenThePasswordCheckAndTheLock_IsAlreadyDeleted()
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);
        GateGrants();
        var roles = new Mock<IRoleMembershipRepository>(MockBehavior.Strict);
        roles.Setup(r => r.GetRolesAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync([RoleNames.User]);
        roles.Setup(r => r.AcquireRoleLockAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        roles.Setup(r => r.FindMemberAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync((RoleMember?)null);

        var outcome = await Service(roles.Object).DeleteAsync(user.Id, Password, null, TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.AlreadyDeleted>();
        _store.Rows.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Delete_MainDoesNotConfirm_SucceedsAsPendingAndWakesTheRetrier()
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);
        GateGrants();
        DeliveryAnswers(delivered: false);

        var outcome = await Service().DeleteAsync(user.Id, Password, null, TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.Deleted>().DataErasure.ShouldBe(DataErasureState.Pending);
        _signal.Verify(s => s.Notify(), Times.Once);
        (await UserExistsAsync(user.Id)).ShouldBeFalse("the account is deleted whatever Main does");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Delete_DeliveryThrows_DoesNotFailTheRequestAndWakesTheRetrier()
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);
        GateGrants();
        _delivery.Setup(d => d.TryDeliverAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("boom"));
        _signal.Setup(s => s.Notify());

        var outcome = await Service().DeleteAsync(user.Id, Password, null, TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.Deleted>().DataErasure.ShouldBe(DataErasureState.Pending);
        _signal.Verify(s => s.Notify(), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public async Task GetInfo_PasswordUser_AsksForThePassword()
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);

        var info = await Service().GetInfoAsync(user.Id, TestContext.Current.CancellationToken);

        info.ShouldBe(new DeletionInfoOutcome.Info(ReauthenticationMethod.Password, LastAdminBlocked: false));
        _gate.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S2")]
    public async Task GetInfo_GoogleOnlyUser_AsksForTheWord()
    {
        var user = await GoogleOnlyAsync("gina@gmail.com");

        var info = await Service().GetInfoAsync(user.Id, TestContext.Current.CancellationToken);

        info.ShouldBe(new DeletionInfoOutcome.Info(ReauthenticationMethod.ConfirmationWord, LastAdminBlocked: false));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-3/S1")]
    public async Task GetInfo_LastAdmin_IsBlockedAndAdminWithAnotherAdminIsNot()
    {
        var admin = await _identity.AddUserAsync("root@example.com", Password, RoleNames.Admin);

        (await Service().GetInfoAsync(admin.Id, TestContext.Current.CancellationToken))
            .ShouldBe(new DeletionInfoOutcome.Info(ReauthenticationMethod.Password, LastAdminBlocked: true));

        await _identity.AddUserAsync("second@example.com", Password, RoleNames.Admin);

        (await Service().GetInfoAsync(admin.Id, TestContext.Current.CancellationToken))
            .ShouldBe(new DeletionInfoOutcome.Info(ReauthenticationMethod.Password, LastAdminBlocked: false));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public async Task GetInfo_UserGone_IsAlreadyDeletedWithARowAndUnauthorizedWithout()
    {
        var gone = Guid.NewGuid();
        _store.Seed(UserErasure.Pending(gone, _time.GetUtcNow()));

        (await Service().GetInfoAsync(gone, TestContext.Current.CancellationToken)).ShouldBeOfType<DeletionInfoOutcome.AlreadyDeleted>();
        (await Service().GetInfoAsync(Guid.NewGuid(), TestContext.Current.CancellationToken)).ShouldBeOfType<DeletionInfoOutcome.Unauthorized>();
    }

    // ---- FEAT-012: the address is captured inside the deletion transaction ----

    private async Task<AppUser> ConfirmedGoogleAsync(string email)
    {
        var user = await GoogleOnlyAsync(email);
        user.EmailConfirmed = true;
        (await _identity.UserManager.UpdateAsync(user)).Succeeded.ShouldBeTrue();
        _identity.Detacher.Detach(user);
        return user;
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S2")]
    public async Task Delete_GoogleAccountWithAConfirmedAddress_CapturesItBetweenThePendingRecordAndTheUserDeleteInOneTransaction()
    {
        var user = await ConfirmedGoogleAsync("gina@gmail.com");
        DeliveryAnswers(delivered: true);
        using var captured = _audit.Collect("auth.deletion_confirmation.captured");

        var outcome = await Service().DeleteAsync(user.Id, null, "DELETE", TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.Deleted>();
        _journal.ShouldBe(["add-pending", "add-confirmation", "delete-user", "deliver"]);
        _transactions.Commits.ShouldBe(1, "the capture is part of the one deletion transaction");
        _transactions.Rollbacks.ShouldBe(0);
        _store.Confirmations.ShouldContainKeyAndValue(user.Id, "gina@gmail.com");
        captured.GetMeasurementSnapshot().ShouldHaveSingleItem().Value.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S1")]
    public async Task Delete_PasswordAccountWithAConfirmedAddress_CapturesIt()
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);
        user.EmailConfirmed = true;
        (await _identity.UserManager.UpdateAsync(user)).Succeeded.ShouldBeTrue();
        _identity.Detacher.Detach(user);
        GateGrants();
        DeliveryAnswers(delivered: true);

        await Service().DeleteAsync(user.Id, Password, null, TestContext.Current.CancellationToken);

        _store.Confirmations.ShouldContainKeyAndValue(user.Id, "anna@example.com");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S4")]
    public async Task Delete_UnconfirmedAddress_StoresNothing_AndNotesTheSkipAtDebugWithTheIdOnly()
    {
        var user = await _identity.AddUserAsync("anna@example.com", Password);
        GateGrants();
        DeliveryAnswers(delivered: true);
        using var captured = _audit.Collect("auth.deletion_confirmation.captured");

        var outcome = await Service().DeleteAsync(user.Id, Password, null, TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.Deleted>();
        _store.Confirmations.ShouldBeEmpty();
        _journal.ShouldContain("add-confirmation");
        captured.GetMeasurementSnapshot().ShouldBeEmpty();
        var skipped = _audit.Logs.GetSnapshot().Where(record => record.Id.Id == 3701).ShouldHaveSingleItem();
        skipped.Level.ShouldBe(LogLevel.Debug);
        skipped.Message.ShouldBe($"No deletion confirmation stored: the account had no confirmed e-mail address. UserId={user.Id}");
        _audit.Logs.GetSnapshot().ShouldNotContain(record => record.Message.Contains("anna", StringComparison.OrdinalIgnoreCase) || record.Message.Contains('@', StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S5")]
    public async Task Delete_PasswordOnlyAccount_NeverGetsAConfirmation_BecauseNoPasswordRegistrationConfirmsItsAddress()
    {
        var user = await _identity.AddUserAsync("pat@example.com", Password);
        user.EmailConfirmed.ShouldBeFalse("registration with a password does not verify the address");
        GateGrants();
        DeliveryAnswers(delivered: true);

        await Service().DeleteAsync(user.Id, Password, null, TestContext.Current.CancellationToken);

        _store.Confirmations.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S9")]
    public async Task Delete_ConfirmationsDisabled_DoesNotEvenTryToCapture()
    {
        _confirmation.Enabled = false;
        var user = await ConfirmedGoogleAsync("gina@gmail.com");
        DeliveryAnswers(delivered: true);

        var outcome = await Service().DeleteAsync(user.Id, null, "DELETE", TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.Deleted>();
        _journal.ShouldBe(["add-pending", "delete-user", "deliver"]);
        _store.Confirmations.ShouldBeEmpty();
        _audit.Logs.GetSnapshot().ShouldNotContain(record => record.Id.Id == 3701, "nothing was skipped, capturing is off");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S9")]
    public async Task Delete_LastAdmin_CapturesNothing()
    {
        var admin = await _identity.AddUserAsync("root@example.com", Password, RoleNames.Admin);
        admin.EmailConfirmed = true;
        (await _identity.UserManager.UpdateAsync(admin)).Succeeded.ShouldBeTrue();
        _identity.Detacher.Detach(admin);

        var outcome = await Service().DeleteAsync(admin.Id, Password, null, TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.LastAdmin>();
        _journal.ShouldNotContain("add-confirmation");
        _store.Confirmations.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S9")]
    public async Task Delete_RoleLockTimeout_CapturesNothing()
    {
        var user = await ConfirmedGoogleAsync("gina@gmail.com");
        _roles.LockAvailable = false;

        var outcome = await Service().DeleteAsync(user.Id, null, "DELETE", TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.LockTimeout>();
        _journal.ShouldNotContain("add-confirmation");
        _store.Confirmations.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S9")]
    public async Task Delete_AlreadyDeletedByAParallelRequest_CapturesNothing()
    {
        var user = await ConfirmedGoogleAsync("gina@gmail.com");
        _store.PrimaryKeyTaken = true;

        var outcome = await Service().DeleteAsync(user.Id, null, "DELETE", TestContext.Current.CancellationToken);

        outcome.ShouldBeOfType<AccountDeletionOutcome.AlreadyDeleted>();
        _journal.ShouldNotContain("add-confirmation");
        _store.Confirmations.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S9")]
    public async Task Delete_TheCaptureFails_TheTransactionFailsLikeAnyDatabaseError_AndTheUserIsNotDeleted()
    {
        var user = await ConfirmedGoogleAsync("gina@gmail.com");
        _store.ConfirmationFailure = new InvalidOperationException("database error");

        await Should.ThrowAsync<InvalidOperationException>(
            () => Service().DeleteAsync(user.Id, null, "DELETE", TestContext.Current.CancellationToken));

        _journal.ShouldBe(["add-pending", "add-confirmation"], "delete-user is never reached");
        _transactions.Commits.ShouldBe(0);
        (await UserExistsAsync(user.Id)).ShouldBeTrue();
        _delivery.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S11")]
    public async Task Delete_TheOutcome_DoesNotRevealWhetherAMailWillBeSent()
    {
        var confirmed = await ConfirmedGoogleAsync("gina@gmail.com");
        var unconfirmed = await GoogleOnlyAsync("gus@gmail.com");
        DeliveryAnswers(delivered: true);

        var first = await Service().DeleteAsync(confirmed.Id, null, "DELETE", TestContext.Current.CancellationToken);
        var second = await Service().DeleteAsync(unconfirmed.Id, null, "DELETE", TestContext.Current.CancellationToken);

        var firstDeleted = first.ShouldBeOfType<AccountDeletionOutcome.Deleted>();
        var secondDeleted = second.ShouldBeOfType<AccountDeletionOutcome.Deleted>();
        (firstDeleted with { DeletedAt = default }).ShouldBe(secondDeleted with { DeletedAt = default });
    }
}
