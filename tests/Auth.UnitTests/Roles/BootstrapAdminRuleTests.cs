using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Roles;
using Microsoft.Extensions.Options;
using Moq;

namespace Auth.UnitTests.Roles;

/// <summary>Every branch of the first-Admin bootstrap rule against a strict mock of the role repository.</summary>
public sealed class BootstrapAdminRuleTests
{
    private const string Owner = "owner@gmail.com";
    private static readonly Guid _user = Guid.Parse("cccccccc-0000-0000-0000-000000000003");

    private readonly Mock<IRoleMembershipRepository> _roles = new(MockBehavior.Strict);

    private BootstrapAdminRule Rule(string? configured) =>
        new(Options.Create(new BootstrapAdminOptions { BootstrapAdminEmail = configured }), _roles.Object);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private void LockAnd(int admins, bool lockAvailable = true)
    {
        _roles.Setup(repository => repository.AcquireRoleLockAsync(Token)).ReturnsAsync(lockAvailable);
        _roles.Setup(repository => repository.CountUsersInRoleAsync(RoleNames.Admin, Token)).ReturnsAsync(admins);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public async Task Evaluate_ConfiguredOwnerWithAnAuthoritativeEmailAndNoAdmin_TakesTheLockAndAddsAdmin()
    {
        LockAnd(admins: 0);
        _roles.Setup(repository => repository.AddToRoleAsync(_user, RoleNames.Admin, Token)).Returns(Task.CompletedTask);

        var outcome = await Rule(Owner).EvaluateAsync(_user, Owner, Owner, emailAuthoritative: true, Token);

        outcome.Decision.ShouldBe(BootstrapDecision.Applied);
        _roles.Verify(repository => repository.AcquireRoleLockAsync(Token), Times.Once);
        _roles.Verify(repository => repository.AddToRoleAsync(_user, RoleNames.Admin, Token), Times.Once);
    }

    [Theory]
    [InlineData("OWNER@Gmail.com")]
    [InlineData("  owner@gmail.com ")]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public async Task Evaluate_ConfiguredEmailIsNormalisedLikeStoredEmails(string configured)
    {
        LockAnd(admins: 0);
        _roles.Setup(repository => repository.AddToRoleAsync(_user, RoleNames.Admin, Token)).Returns(Task.CompletedTask);

        (await Rule(configured).EvaluateAsync(_user, "Owner@gmail.com", Owner, true, Token)).Decision.ShouldBe(BootstrapDecision.Applied);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S4")]
    public async Task Evaluate_AnAdminAlreadyExists_IsIgnoredAndNothingIsAdded()
    {
        LockAnd(admins: 1);

        var outcome = await Rule(Owner).EvaluateAsync(_user, Owner, Owner, true, Token);

        outcome.Decision.ShouldBe(BootstrapDecision.Ignored);
        outcome.IgnoredReason.ShouldBe(BootstrapIgnoredReason.AdminExists);
        _roles.Verify(repository => repository.AddToRoleAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _roles.Verify(repository => repository.AcquireRoleLockAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S4")]
    public async Task Evaluate_AnAdminAppearsBetweenThePreCheckAndTheLock_IsStillIgnoredUnderTheLock()
    {
        _roles.Setup(repository => repository.AcquireRoleLockAsync(Token)).ReturnsAsync(true);
        _roles.SetupSequence(repository => repository.CountUsersInRoleAsync(RoleNames.Admin, Token)).ReturnsAsync(0).ReturnsAsync(1);

        var outcome = await Rule(Owner).EvaluateAsync(_user, Owner, Owner, true, Token);

        outcome.IgnoredReason.ShouldBe(BootstrapIgnoredReason.AdminExists);
        _roles.Verify(repository => repository.AddToRoleAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S4")]
    public async Task Evaluate_TheOwnerIsAlreadyTheAdmin_IsIgnoredBecauseAnAdminExists()
    {
        LockAnd(admins: 1);

        (await Rule(Owner).EvaluateAsync(_user, Owner, Owner, true, Token)).IgnoredReason.ShouldBe(BootstrapIgnoredReason.AdminExists);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public async Task Evaluate_LockTimeout_IsIgnoredAndNothingIsCountedOrAdded()
    {
        _roles.Setup(repository => repository.AcquireRoleLockAsync(Token)).ReturnsAsync(false);
        _roles.Setup(repository => repository.CountUsersInRoleAsync(RoleNames.Admin, Token)).ReturnsAsync(0);

        var outcome = await Rule(Owner).EvaluateAsync(_user, Owner, Owner, true, Token);

        outcome.Decision.ShouldBe(BootstrapDecision.Ignored);
        outcome.IgnoredReason.ShouldBe(BootstrapIgnoredReason.LockTimeout);
        _roles.Verify(repository => repository.AcquireRoleLockAsync(Token), Times.Once);
        _roles.Verify(repository => repository.AddToRoleAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S5")]
    public async Task Evaluate_AnotherEmail_DoesNotApplyAndTouchesNoDatabase()
    {
        var outcome = await Rule(Owner).EvaluateAsync(_user, "someone.else@gmail.com", "someone.else@gmail.com", true, Token);

        outcome.ShouldBeSameAs(BootstrapOutcome.NotApplicable);
        _roles.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [Trait("AC", "FEAT-003/US-7/S6")]
    public async Task Evaluate_NotConfigured_NeverApplies(string? configured)
    {
        var outcome = await Rule(configured).EvaluateAsync(_user, Owner, Owner, true, Token);

        outcome.ShouldBeSameAs(BootstrapOutcome.NotApplicable);
        _roles.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public async Task Evaluate_EmailThatGoogleDoesNotVouchFor_DoesNotApply()
    {
        var outcome = await Rule("owner@outlook.com").EvaluateAsync(_user, "owner@outlook.com", "owner@outlook.com", emailAuthoritative: false, Token);

        outcome.ShouldBeSameAs(BootstrapOutcome.NotApplicable);
        _roles.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S5")]
    public async Task Evaluate_ReturningAccountWhoseGoogleEmailChangedToTheBootstrapEmail_DoesNotApplyBecauseTheStoredEmailDiffers()
    {
        // The account is found by its Google id; Google now reports the owner's address, but the account was created with another one.
        var outcome = await Rule(Owner).EvaluateAsync(_user, "stranger@gmail.com", Owner, true, Token);

        outcome.ShouldBeSameAs(BootstrapOutcome.NotApplicable);
        _roles.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S5")]
    public async Task Evaluate_AccountWithNoStoredEmail_DoesNotApply()
    {
        (await Rule(Owner).EvaluateAsync(_user, null, Owner, true, Token)).ShouldBeSameAs(BootstrapOutcome.NotApplicable);
        _roles.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public void Outcomes_NotApplicableAppliedAndIgnored_CarryTheirDecisionAndReason()
    {
        BootstrapOutcome.NotApplicable.Decision.ShouldBe(BootstrapDecision.NotApplicable);
        BootstrapOutcome.Applied.Decision.ShouldBe(BootstrapDecision.Applied);
        BootstrapOutcome.Applied.IgnoredReason.ShouldBeNull();
        BootstrapOutcome.Ignored(BootstrapIgnoredReason.LockTimeout).IgnoredReason.ShouldBe(BootstrapIgnoredReason.LockTimeout);
    }
}
