using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Roles;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Roles;

/// <summary>
/// The grant and revoke rules against strict mocks of the repository and the session repository: any call a test did not expect
/// fails it, so "nothing is written" is asserted for every refusal and every no-op.
/// </summary>
public sealed class RoleManagementServiceTests
{
    private static readonly Guid _actor = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid _target = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    private static readonly DateTimeOffset _now = new(2026, 10, 9, 12, 0, 0, TimeSpan.Zero);
    private const string TargetEmail = "ben@gmail.com";

    private readonly Mock<IRoleMembershipRepository> _roles = new(MockBehavior.Strict);
    private readonly Mock<IRefreshSessionRepository> _sessions = new(MockBehavior.Strict);
    private readonly RecordingTransactionRunner _transactions = new();
    private readonly RoleManagementService _service;

    public RoleManagementServiceTests()
    {
        _service = new RoleManagementService(_roles.Object, _sessions.Object, _transactions, new FakeTimeProvider(_now));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private void Lock(bool acquired = true) =>
        _roles.Setup(repository => repository.AcquireRoleLockAsync(It.IsAny<CancellationToken>())).ReturnsAsync(acquired);

    private void ActorRoles(params string[] roles) =>
        _roles.Setup(repository => repository.GetRolesAsync(_actor, It.IsAny<CancellationToken>())).ReturnsAsync(roles);

    private void Target(bool exists = true) =>
        _roles.Setup(repository => repository.FindMemberAsync(_target, It.IsAny<CancellationToken>()))
            .ReturnsAsync(exists ? new RoleMember(_target, TargetEmail) : null);

    private void TargetRoles(params string[] roles) =>
        _roles.Setup(repository => repository.GetRolesAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync(roles);

    private void Eligible(bool eligible) => Eligibility(eligible ? StaffEligibility.Eligible : StaffEligibility.EmailNotVerified);

    private void Eligibility(StaffEligibility eligibility) =>
        _roles.Setup(repository => repository.GetStaffEligibilityAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync(eligibility);

    private void AdminCount(int count) =>
        _roles.Setup(repository => repository.CountUsersInRoleAsync(RoleNames.Admin, It.IsAny<CancellationToken>())).ReturnsAsync(count);

    // ---- grant ----

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S1")]
    [Trait("AC", "FEAT-003/US-12/S4")]
    public async Task Grant_ModeratorToAnEligibleUser_TakesTheLockFirstThenChecksTheRulesInOrderAndOnlyAddsTheRole()
    {
        var sequence = new MockSequence();
        _roles.InSequence(sequence).Setup(repository => repository.AcquireRoleLockAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _roles.InSequence(sequence).Setup(repository => repository.GetRolesAsync(_actor, It.IsAny<CancellationToken>())).ReturnsAsync([RoleNames.User, RoleNames.Admin]);
        _roles.InSequence(sequence).Setup(repository => repository.FindMemberAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync(new RoleMember(_target, TargetEmail));
        _roles.InSequence(sequence).Setup(repository => repository.GetRolesAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync([RoleNames.User]);
        _roles.InSequence(sequence).Setup(repository => repository.GetStaffEligibilityAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync(StaffEligibility.Eligible);
        _roles.InSequence(sequence).Setup(repository => repository.AddToRoleAsync(_target, RoleNames.Moderator, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _roles.InSequence(sequence).Setup(repository => repository.GetRolesAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync([RoleNames.User, RoleNames.Moderator]);

        var result = await _service.GrantAsync(_actor, _target, RoleNames.Moderator, Token);

        result.Outcome.ShouldBe(RoleChangeOutcome.Applied);
        result.Roles.ShouldBe([RoleNames.User, RoleNames.Moderator]);
        result.TargetEmail.ShouldBe(TargetEmail);
        result.SessionsRevoked.ShouldBe(0);
        _transactions.Commits.ShouldBe(1);
        _transactions.Rollbacks.ShouldBe(0);
        _roles.VerifyAll();
        _sessions.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S2")]
    [Trait("AC", "FEAT-030/US-1/S2")]
    public async Task Grant_AdminToAModerator_AddsAdminWithoutTouchingTheStampOrTheSessions()
    {
        Lock();
        ActorRoles(RoleNames.User, RoleNames.Admin);
        Target();
        TargetRoles(RoleNames.User, RoleNames.Moderator);
        Eligible(true);
        _roles.Setup(repository => repository.AddToRoleAsync(_target, RoleNames.Admin, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await _service.GrantAsync(_actor, _target, RoleNames.Admin, Token);

        result.Outcome.ShouldBe(RoleChangeOutcome.Applied);
        _roles.Verify(repository => repository.UpdateSecurityStampAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _sessions.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S3")]
    public async Task Grant_RoleTheUserAlreadyHolds_IsANoOpWithoutAnyWrite()
    {
        Lock();
        ActorRoles(RoleNames.User, RoleNames.Admin);
        Target();
        TargetRoles(RoleNames.User, RoleNames.Moderator);

        var result = await _service.GrantAsync(_actor, _target, RoleNames.Moderator, Token);

        result.Outcome.ShouldBe(RoleChangeOutcome.NoOp);
        result.Changed.ShouldBeFalse();
        result.Roles.ShouldBe([RoleNames.User, RoleNames.Moderator]);
        _roles.Verify(repository => repository.AddToRoleAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _roles.Verify(repository => repository.GetStaffEligibilityAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _sessions.VerifyNoOtherCalls();
        _transactions.Rollbacks.ShouldBe(1);
        _transactions.Commits.ShouldBe(0);
    }

    [Theory]
    [Trait("AC", "FEAT-003/US-5/S6")]
    [Trait("AC", "FEAT-030/US-1/S3")]
    [Trait("AC", "FEAT-030/US-1/S4")]
    [Trait("AC", "FEAT-030/US-1/S6")]
    [InlineData(StaffEligibility.EmailNotVerified)]
    [InlineData(StaffEligibility.GoogleEmailNotAuthoritative)]
    public async Task Grant_ToAnAccountWithoutAProvenEmail_IsNotEligibleCarriesTheReasonAndNothingIsWritten(StaffEligibility reason)
    {
        Lock();
        ActorRoles(RoleNames.User, RoleNames.Admin);
        Target();
        TargetRoles(RoleNames.User);
        Eligibility(reason);

        var result = await _service.GrantAsync(_actor, _target, RoleNames.Moderator, Token);

        result.Outcome.ShouldBe(RoleChangeOutcome.NotEligible);
        result.Eligibility.ShouldBe(reason);
        result.TargetEmail.ShouldBe(TargetEmail);
        result.Roles.ShouldBeEmpty();
        _roles.Verify(repository => repository.AddToRoleAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _transactions.Rollbacks.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-030/US-1/S8")]
    public async Task Grant_RefusedAsNotVerified_ThenVerified_SecondGrantApplies_NoStickyState()
    {
        Lock();
        ActorRoles(RoleNames.User, RoleNames.Admin);
        Target();
        _roles.SetupSequence(repository => repository.GetRolesAsync(_target, It.IsAny<CancellationToken>()))
            .ReturnsAsync([RoleNames.User])
            .ReturnsAsync([RoleNames.User])
            .ReturnsAsync([RoleNames.User, RoleNames.Moderator]);
        _roles.SetupSequence(repository => repository.GetStaffEligibilityAsync(_target, It.IsAny<CancellationToken>()))
            .ReturnsAsync(StaffEligibility.EmailNotVerified)
            .ReturnsAsync(StaffEligibility.Eligible);
        _roles.Setup(repository => repository.AddToRoleAsync(_target, RoleNames.Moderator, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var before = await _service.GrantAsync(_actor, _target, RoleNames.Moderator, Token);
        var after = await _service.GrantAsync(_actor, _target, RoleNames.Moderator, Token);

        before.Outcome.ShouldBe(RoleChangeOutcome.NotEligible);
        before.Eligibility.ShouldBe(StaffEligibility.EmailNotVerified);
        after.Outcome.ShouldBe(RoleChangeOutcome.Applied);
        _roles.Verify(repository => repository.AddToRoleAsync(_target, RoleNames.Moderator, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S5")]
    [Trait("AC", "FEAT-030/US-1/S7")]
    public async Task Grant_ToAnUnknownUser_IsNotFoundAndNothingIsWritten()
    {
        Lock();
        ActorRoles(RoleNames.User, RoleNames.Admin);
        Target(exists: false);

        var result = await _service.GrantAsync(_actor, _target, RoleNames.Moderator, Token);

        result.Outcome.ShouldBe(RoleChangeOutcome.NotFound);
        result.TargetEmail.ShouldBeNull();
        _roles.Verify(repository => repository.AddToRoleAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("User")]
    [InlineData("user")]
    [InlineData("moderator")]
    [InlineData("ADMIN")]
    [InlineData("SuperAdmin")]
    [InlineData("")]
    [InlineData(" Moderator")]
    [Trait("AC", "FEAT-003/US-5/S4")]
    [Trait("AC", "FEAT-003/US-6/S6")]
    public async Task GrantAndRevoke_AnyRoleOtherThanExactlyModeratorOrAdmin_IsRejectedBeforeAnyDatabaseCall(string role)
    {
        await Should.ThrowAsync<ArgumentException>(() => _service.GrantAsync(_actor, _target, role, Token));
        await Should.ThrowAsync<ArgumentException>(() => _service.RevokeAsync(_actor, _target, role, Token));

        _roles.VerifyNoOtherCalls();
        _sessions.VerifyNoOtherCalls();
        _transactions.Commits.ShouldBe(0);
        _transactions.Rollbacks.ShouldBe(0);
    }

    // ---- caller and lock ----

    [Theory]
    [InlineData("User")]
    [InlineData("Moderator")]
    [Trait("AC", "FEAT-003/US-5/S11")]
    [Trait("AC", "FEAT-003/US-5/S7")]
    [Trait("AC", "FEAT-003/US-5/S8")]
    public async Task GrantAndRevoke_CallerWhoNoLongerHoldsAdminInTheDatabase_IsForbiddenAndNothingElseHappens(string callerRole)
    {
        Lock();
        ActorRoles(RoleNames.User, callerRole);

        var grant = await _service.GrantAsync(_actor, _target, RoleNames.Admin, Token);
        var revoke = await _service.RevokeAsync(_actor, _target, RoleNames.Admin, Token);

        grant.Outcome.ShouldBe(RoleChangeOutcome.Forbidden);
        revoke.Outcome.ShouldBe(RoleChangeOutcome.Forbidden);
        _roles.Verify(repository => repository.FindMemberAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _roles.Verify(repository => repository.AddToRoleAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _sessions.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S11")]
    public async Task Grant_CallerWithNoRolesAtAll_IsForbidden()
    {
        Lock();
        ActorRoles();

        (await _service.GrantAsync(_actor, _target, RoleNames.Moderator, Token)).Outcome.ShouldBe(RoleChangeOutcome.Forbidden);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S1")]
    public async Task GrantAndRevoke_LockTimeout_ReportsItAndTouchesNothingElse()
    {
        Lock(acquired: false);

        var grant = await _service.GrantAsync(_actor, _target, RoleNames.Moderator, Token);
        var revoke = await _service.RevokeAsync(_actor, _target, RoleNames.Admin, Token);

        grant.Outcome.ShouldBe(RoleChangeOutcome.LockTimeout);
        revoke.Outcome.ShouldBe(RoleChangeOutcome.LockTimeout);
        _roles.Verify(repository => repository.AcquireRoleLockAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        _roles.VerifyNoOtherCalls();
        _sessions.VerifyNoOtherCalls();
        _transactions.Rollbacks.ShouldBe(2);
    }

    // ---- revoke ----

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S1")]
    [Trait("AC", "FEAT-003/US-8/S2")]
    public async Task Revoke_Moderator_RemovesItChangesTheStampAndEndsEverySessionOfTheTarget()
    {
        Lock();
        ActorRoles(RoleNames.User, RoleNames.Admin);
        Target();
        TargetRoles(RoleNames.User, RoleNames.Moderator);
        _roles.Setup(repository => repository.RemoveFromRoleAsync(_target, RoleNames.Moderator, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _roles.Setup(repository => repository.UpdateSecurityStampAsync(_target, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _sessions.Setup(repository => repository.RevokeAllActiveSessionsAsync(_target, RevocationReason.RoleRevoked, _now, It.IsAny<CancellationToken>())).ReturnsAsync(2);

        var result = await _service.RevokeAsync(_actor, _target, RoleNames.Moderator, Token);

        result.Outcome.ShouldBe(RoleChangeOutcome.Applied);
        result.SessionsRevoked.ShouldBe(2);
        _roles.Verify(repository => repository.CountUsersInRoleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _roles.Verify(repository => repository.RemoveFromRoleAsync(_target, RoleNames.Moderator, It.IsAny<CancellationToken>()), Times.Once);
        _sessions.Verify(repository => repository.RevokeAllActiveSessionsAsync(_target, RevocationReason.RoleRevoked, _now, It.IsAny<CancellationToken>()), Times.Once);
        _transactions.Commits.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S2")]
    public async Task Revoke_AdminWhileTwoAdminsExist_Succeeds()
    {
        Lock();
        ActorRoles(RoleNames.User, RoleNames.Admin);
        Target();
        TargetRoles(RoleNames.User, RoleNames.Admin);
        AdminCount(2);
        _roles.Setup(repository => repository.RemoveFromRoleAsync(_target, RoleNames.Admin, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _roles.Setup(repository => repository.UpdateSecurityStampAsync(_target, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _sessions.Setup(repository => repository.RevokeAllActiveSessionsAsync(_target, RevocationReason.RoleRevoked, _now, It.IsAny<CancellationToken>())).ReturnsAsync(0);

        var result = await _service.RevokeAsync(_actor, _target, RoleNames.Admin, Token);

        result.Outcome.ShouldBe(RoleChangeOutcome.Applied);
        result.SessionsRevoked.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S3")]
    public async Task Revoke_OwnAdminRoleWhileAnotherAdminExists_Succeeds()
    {
        Lock();
        _roles.Setup(repository => repository.GetRolesAsync(_actor, It.IsAny<CancellationToken>())).ReturnsAsync([RoleNames.User, RoleNames.Admin]);
        _roles.Setup(repository => repository.FindMemberAsync(_actor, It.IsAny<CancellationToken>())).ReturnsAsync(new RoleMember(_actor, "owner@gmail.com"));
        AdminCount(2);
        _roles.Setup(repository => repository.RemoveFromRoleAsync(_actor, RoleNames.Admin, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _roles.Setup(repository => repository.UpdateSecurityStampAsync(_actor, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _sessions.Setup(repository => repository.RevokeAllActiveSessionsAsync(_actor, RevocationReason.RoleRevoked, _now, It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var result = await _service.RevokeAsync(_actor, _actor, RoleNames.Admin, Token);

        result.Outcome.ShouldBe(RoleChangeOutcome.Applied);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("AC", "FEAT-003/US-6/S4")]
    public async Task Revoke_TheLastAdmin_IsRefusedForTheAdminThemselvesAndForAnyoneElse(bool self)
    {
        var target = self ? _actor : _target;
        Lock();
        _roles.Setup(repository => repository.GetRolesAsync(_actor, It.IsAny<CancellationToken>())).ReturnsAsync([RoleNames.User, RoleNames.Admin]);
        _roles.Setup(repository => repository.FindMemberAsync(target, It.IsAny<CancellationToken>())).ReturnsAsync(new RoleMember(target, "owner@gmail.com"));
        if (!self)
        {
            TargetRoles(RoleNames.User, RoleNames.Admin);
        }

        AdminCount(1);

        var result = await _service.RevokeAsync(_actor, target, RoleNames.Admin, Token);

        result.Outcome.ShouldBe(RoleChangeOutcome.LastAdmin);
        _roles.Verify(repository => repository.RemoveFromRoleAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _roles.Verify(repository => repository.UpdateSecurityStampAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _sessions.VerifyNoOtherCalls();
        _transactions.Rollbacks.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S7")]
    public async Task Revoke_RoleTheUserDoesNotHold_IsANoOpWithoutStampOrSessionChange()
    {
        Lock();
        ActorRoles(RoleNames.User, RoleNames.Admin);
        Target();
        TargetRoles(RoleNames.User);

        var result = await _service.RevokeAsync(_actor, _target, RoleNames.Moderator, Token);

        result.Outcome.ShouldBe(RoleChangeOutcome.NoOp);
        result.Roles.ShouldBe([RoleNames.User]);
        _roles.Verify(repository => repository.RemoveFromRoleAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _roles.Verify(repository => repository.UpdateSecurityStampAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _sessions.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S7")]
    public async Task Revoke_AdminFromAUserWhoIsNotAdmin_IsANoOpEvenWhenOnlyOneAdminExists()
    {
        Lock();
        ActorRoles(RoleNames.User, RoleNames.Admin);
        Target();
        TargetRoles(RoleNames.User);

        var result = await _service.RevokeAsync(_actor, _target, RoleNames.Admin, Token);

        result.Outcome.ShouldBe(RoleChangeOutcome.NoOp);
        _roles.Verify(repository => repository.CountUsersInRoleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S8")]
    public async Task Revoke_FromAnUnknownUser_IsNotFound()
    {
        Lock();
        ActorRoles(RoleNames.User, RoleNames.Admin);
        Target(exists: false);

        (await _service.RevokeAsync(_actor, _target, RoleNames.Moderator, Token)).Outcome.ShouldBe(RoleChangeOutcome.NotFound);
    }

    // ---- logic-level concurrency over the in-memory database ----

    private sealed class World : IDisposable
    {
        public World()
        {
            Identity = TestIdentity.Create();
            Roles = new InMemoryRoleMembershipRepository(Identity.UserManager, Identity.Store);
            Sessions = new InMemoryRefreshSessionRepository(id => Identity.Store.Users.FirstOrDefault(user => user.Id == id)?.SecurityStamp);
            Service = new RoleManagementService(Roles, Sessions, Identity.Transactions, new FakeTimeProvider(_now));
        }

        public TestIdentity Identity { get; }

        public InMemoryRoleMembershipRepository Roles { get; }

        public InMemoryRefreshSessionRepository Sessions { get; }

        public RoleManagementService Service { get; }

        public async Task<AppUser> AdminAsync(string email)
        {
            var user = await Identity.AddUserAsync(email, "Sunny-Meadow-42", RoleNames.User);
            user.GoogleEmailAuthoritative = true;
            user.EmailConfirmed = true;
            Identity.Store.SeedLogin(user, "Google", "sub-" + email);
            await Identity.UserManager.AddToRoleAsync(user, RoleNames.Admin);
            return user;
        }

        public void Dispose() => Identity.Dispose();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S5")]
    public async Task TwoAdminsDemoteEachOther_SequentiallyUnderTheLock_TheSecondIsForbiddenAndOneAdminRemains()
    {
        using var world = new World();
        var first = await world.AdminAsync("one@gmail.com");
        var second = await world.AdminAsync("four@gmail.com");

        var winner = await world.Service.RevokeAsync(first.Id, second.Id, RoleNames.Admin, Token);
        var loser = await world.Service.RevokeAsync(second.Id, first.Id, RoleNames.Admin, Token);

        winner.Outcome.ShouldBe(RoleChangeOutcome.Applied);
        loser.Outcome.ShouldBe(RoleChangeOutcome.Forbidden);
        world.Identity.Store.RolesOf(first.Id).ShouldContain(RoleNames.Admin);
        world.Identity.Store.RolesOf(second.Id).ShouldNotContain(RoleNames.Admin);
        (await world.Roles.CountUsersInRoleAsync(RoleNames.Admin, Token)).ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S5")]
    public async Task TwoAdminsDemoteEachOther_WhenTheSecondCallerStillHoldsAdmin_TheSecondIsTheLastAdminConflict()
    {
        using var world = new World();
        var first = await world.AdminAsync("one@gmail.com");
        var second = await world.AdminAsync("four@gmail.com");

        // The callers' policy checks both passed earlier; under the lock the calls are serialised. This order has the first
        // Admin remove themselves, then the other (now the only Admin) tries to remove themselves.
        var selfRemoval = await world.Service.RevokeAsync(first.Id, first.Id, RoleNames.Admin, Token);
        var lastAdmin = await world.Service.RevokeAsync(second.Id, second.Id, RoleNames.Admin, Token);

        selfRemoval.Outcome.ShouldBe(RoleChangeOutcome.Applied);
        lastAdmin.Outcome.ShouldBe(RoleChangeOutcome.LastAdmin);
        world.Identity.Store.RolesOf(second.Id).ShouldContain(RoleNames.Admin);
        (await world.Roles.CountUsersInRoleAsync(RoleNames.Admin, Token)).ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S5")]
    public async Task AdminsRevokingEachOther_InEitherOrder_NeverLeavesZeroAdmins()
    {
        foreach (var firstActsFirst in new[] { true, false })
        {
            using var world = new World();
            var one = await world.AdminAsync("one@gmail.com");
            var four = await world.AdminAsync("four@gmail.com");
            var calls = firstActsFirst
                ? new[] { (one.Id, four.Id), (four.Id, one.Id), (one.Id, one.Id), (four.Id, four.Id) }
                : new[] { (four.Id, one.Id), (one.Id, four.Id), (four.Id, four.Id), (one.Id, one.Id) };

            foreach (var (actor, target) in calls)
            {
                await world.Service.RevokeAsync(actor, target, RoleNames.Admin, Token);
                (await world.Roles.CountUsersInRoleAsync(RoleNames.Admin, Token)).ShouldBeGreaterThanOrEqualTo(1);
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-8/S2")]
    public async Task Revoke_OverTheInMemoryDatabase_ChangesTheStampAndRevokesTheSessionsOfTheTargetOnly()
    {
        using var world = new World();
        var admin = await world.AdminAsync("one@gmail.com");
        var moderator = await world.Identity.AddUserAsync("mod@gmail.com", "Sunny-Meadow-42", RoleNames.Moderator);
        await world.Identity.UserManager.AddToRoleAsync(moderator, RoleNames.User);
        var bystander = await world.Identity.AddUserAsync("by@gmail.com", "Sunny-Meadow-42");
        var stampBefore = moderator.SecurityStamp;
        var phone = await SessionAsync(world, moderator);
        var laptop = await SessionAsync(world, moderator);
        var other = await SessionAsync(world, bystander);

        var result = await world.Service.RevokeAsync(admin.Id, moderator.Id, RoleNames.Moderator, Token);

        result.Outcome.ShouldBe(RoleChangeOutcome.Applied);
        result.SessionsRevoked.ShouldBe(2);
        result.Roles.ShouldBe([RoleNames.User]);
        moderator.SecurityStamp.ShouldNotBe(stampBefore);
        phone.RevokedAt.ShouldNotBeNull();
        phone.RevocationReason.ShouldBe(RevocationReason.RoleRevoked);
        laptop.RevokedAt.ShouldNotBeNull();
        other.RevokedAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S1")]
    public async Task Grant_OverTheInMemoryDatabase_IsAdditiveAndLeavesTheStampAlone()
    {
        using var world = new World();
        var admin = await world.AdminAsync("one@gmail.com");
        var ben = await world.AdminAsync("ben@gmail.com");
        await world.Identity.UserManager.RemoveFromRoleAsync(ben, RoleNames.Admin);
        var stampBefore = ben.SecurityStamp;

        var moderator = await world.Service.GrantAsync(admin.Id, ben.Id, RoleNames.Moderator, Token);
        var both = await world.Service.GrantAsync(admin.Id, ben.Id, RoleNames.Admin, Token);

        moderator.Roles.ShouldBe([RoleNames.User, RoleNames.Moderator], ignoreOrder: true);
        both.Roles.ShouldBe([RoleNames.User, RoleNames.Moderator, RoleNames.Admin], ignoreOrder: true);
        ben.SecurityStamp.ShouldBe(stampBefore);
    }

    private static async Task<RefreshSession> SessionAsync(World world, AppUser user)
    {
        var session = new RefreshSession { UserId = user.Id, ExpiresAt = _now.AddDays(30), CreatedAt = _now, StampHash = SecurityStampHasher.Hash(user.SecurityStamp!) };
        var token = new RefreshToken { TokenHash = Guid.NewGuid().ToByteArray(), CreatedAt = _now };
        await world.Sessions.AddSessionWithTokenAsync(session, token, TestContext.Current.CancellationToken);
        return session;
    }
}
