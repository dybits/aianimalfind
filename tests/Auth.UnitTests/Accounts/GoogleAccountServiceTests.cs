using Auth.Infrastructure.Accounts;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Roles;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Accounts;

/// <summary>
/// The Google account rules (create, returning, link, conflicts) with a real <c>UserManager</c> over the in-memory store, a
/// transaction double that rolls the store back, and a strict mock of the refresh-session repository: any session call a
/// test did not expect fails it.
/// </summary>
public sealed class GoogleAccountServiceTests : IDisposable
{
    private const string Sub = "113456789012345678901";
    private const string OtherSub = "999999999999999999999";
    private const string Email = "anna.k@gmail.com";
    private const string Password = "Sunny-Meadow-42";
    private static readonly DateTimeOffset _now = new(2026, 10, 6, 12, 0, 0, TimeSpan.Zero);

    private readonly TestIdentity _identity = TestIdentity.Create();
    private readonly Mock<IRefreshSessionRepository> _sessions = new(MockBehavior.Strict);
    private readonly Mock<IUniqueConstraintDetector> _detector = new();
    private readonly Mock<IBootstrapAdminRule> _bootstrap = new();
    private readonly FakeTimeProvider _time = new(_now);
    private readonly GoogleAccountService _service;

    public GoogleAccountServiceTests()
    {
        _detector.Setup(detector => detector.IsUniqueViolation(It.IsAny<DbUpdateException>())).Returns(true);
        _bootstrap
            .Setup(rule => rule.EvaluateAsync(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BootstrapOutcome.NotApplicable);
        _service = new GoogleAccountService(_identity.UserManager, _sessions.Object, _identity.Transactions, _detector.Object, _bootstrap.Object, _time);
    }

    public void Dispose() => _identity.Dispose();

    private Task<GoogleAccountResolution> ResolveAsync(string sub = Sub, string email = Email, bool authoritative = true) =>
        _service.ResolveAsync(sub, email, authoritative, TestContext.Current.CancellationToken);

    private void SetupRevoke(Guid userId, int revoked) =>
        _sessions
            .Setup(repository => repository.RevokeAllActiveSessionsAsync(userId, RevocationReason.GoogleLinked, _now, It.IsAny<CancellationToken>()))
            .ReturnsAsync(revoked);

    private AppUser SeedGoogleAccount(string email = Email, string sub = Sub, params string[] roles)
    {
        var user = new AppUser
        {
            UserName = email,
            Email = email,
            NormalizedUserName = email.ToUpperInvariant(),
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true,
            SecurityStamp = Guid.NewGuid().ToString(),
            LockoutEnabled = true,
            CreatedAt = _now.AddDays(-5),
        };
        _identity.Store.Seed(user, roles.Length == 0 ? [RoleNames.User] : roles);
        _identity.Store.SeedLogin(user, "Google", sub);
        return user;
    }

    private Task<AppUser> AddPasswordAccountAsync(string email = Email, string role = RoleNames.User) =>
        _identity.AddUserAsync(email, Password, role);

    // ---- create ----

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public async Task Resolve_NoAccountForTheEmail_CreatesAConfirmedPasswordlessUserWithTheRoleUserOnlyAndAGoogleLogin()
    {
        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.New);
        result.SignsIn.ShouldBeTrue();
        var user = _identity.Store.Users.ShouldHaveSingleItem();
        result.UserId.ShouldBe(user.Id);
        user.Email.ShouldBe(Email);
        user.UserName.ShouldBe(Email);
        user.NormalizedEmail.ShouldBe(Email.ToUpperInvariant());
        user.PasswordHash.ShouldBeNull();
        user.EmailConfirmed.ShouldBeTrue();
        user.CreatedAt.ShouldBe(_now);
        user.SecurityStamp.ShouldNotBeNullOrEmpty();
        _identity.Store.RolesOf(user.Id).ShouldBe([RoleNames.User]);
        _identity.Store.LoginsOf(user.Id).ShouldBe([("Google", Sub)]);
        _sessions.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public async Task Resolve_NewAccountFromANonAuthoritativeEmail_IsStillCreated()
    {
        var result = await ResolveAsync(email: "anna@outlook.com", authoritative: false);

        result.Outcome.ShouldBe(GoogleAccountOutcome.New);
        _identity.Store.Users.ShouldHaveSingleItem().Email.ShouldBe("anna@outlook.com");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public async Task Resolve_NewAccount_NeverReceivesAnyRoleOtherThanUser()
    {
        await ResolveAsync();
        await ResolveAsync(sub: OtherSub, email: "ben@gmail.com");

        _identity.Store.Users.ShouldAllBe(user => _identity.Store.RolesOf(user.Id).SequenceEqual(new[] { RoleNames.User }));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public async Task Resolve_EmailThatIdentityRefuses_IsReportedAndNothingIsCreated()
    {
        var result = await ResolveAsync(email: "not-an-email");

        result.Outcome.ShouldBe(GoogleAccountOutcome.InvalidEmail);
        result.SignsIn.ShouldBeFalse();
        _identity.Store.Users.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public async Task Resolve_MissingRoleInTheStore_RollsTheNewAccountBackAndFailsLoudly()
    {
        _identity.Store.AddToRoleFailure = new InvalidOperationException("role User not found");

        await Should.ThrowAsync<InvalidOperationException>(() => ResolveAsync());

        _identity.Store.Users.ShouldBeEmpty();
    }

    // ---- returning ----

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S2")]
    public async Task Resolve_ReturningGoogleUser_ReturnsTheSameAccountAndCreatesNothing()
    {
        var existing = SeedGoogleAccount();

        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.Returning);
        result.UserId.ShouldBe(existing.Id);
        result.EmailMatches.ShouldBeTrue();
        _identity.Store.Users.ShouldHaveSingleItem();
        _identity.Store.LoginsOf(existing.Id).ShouldHaveSingleItem();
        _sessions.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S3")]
    public async Task Resolve_ReturningUserWhoseGoogleEmailChanged_IsRecognisedBySubjectAndTheStoredEmailDoesNotChange()
    {
        var existing = SeedGoogleAccount();

        var result = await ResolveAsync(email: "anna.new@gmail.com");

        result.Outcome.ShouldBe(GoogleAccountOutcome.Returning);
        result.UserId.ShouldBe(existing.Id);
        result.EmailMatches.ShouldBeFalse();
        var stored = _identity.Store.Users.ShouldHaveSingleItem();
        stored.Email.ShouldBe(Email);
        stored.NormalizedEmail.ShouldBe(Email.ToUpperInvariant());
        stored.UserName.ShouldBe(Email);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S8")]
    public async Task Resolve_ReturningUserWhoseAccountIsPasswordLocked_StillSignsIn()
    {
        var existing = SeedGoogleAccount();
        existing.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);
        existing.AccessFailedCount = 4;

        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.Returning);
        existing.LockoutEnd.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S3")]
    public async Task Resolve_ReturningUserIsFoundBySubjectEvenWhenTheEmailIsNotAuthoritative()
    {
        SeedGoogleAccount(email: "anna@outlook.com");

        var result = await ResolveAsync(email: "anna@outlook.com", authoritative: false);

        result.Outcome.ShouldBe(GoogleAccountOutcome.Returning);
    }

    // ---- record of authority (SEC-F3-02, D3) ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("AC", "FEAT-003/US-5/S6")]
    public async Task Resolve_NewAccount_RecordsWhetherGoogleIsTheAuthorityForTheEmail(bool authoritative)
    {
        var result = await ResolveAsync(email: authoritative ? Email : "anna@outlook.com", authoritative: authoritative);

        result.Outcome.ShouldBe(GoogleAccountOutcome.New);
        _identity.Store.Users.ShouldHaveSingleItem().GoogleEmailAuthoritative.ShouldBe(authoritative);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S6")]
    public async Task Resolve_LinkOfAPasswordAccount_RecordsTheAuthority()
    {
        var anna = await AddPasswordAccountAsync();
        anna.GoogleEmailAuthoritative.ShouldBeFalse();
        SetupRevoke(anna.Id, 0);

        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.Linked);
        _identity.Store.Users.ShouldHaveSingleItem().GoogleEmailAuthoritative.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S6")]
    public async Task Resolve_LinkNotAllowed_LeavesTheRecordOfAuthorityFalse()
    {
        var anna = await AddPasswordAccountAsync("anna@outlook.com");

        var result = await ResolveAsync(email: "anna@outlook.com", authoritative: false);

        result.Outcome.ShouldBe(GoogleAccountOutcome.LinkNotAllowed);
        anna.GoogleEmailAuthoritative.ShouldBeFalse();
        _identity.Store.LoginsOf(anna.Id).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S6")]
    public async Task Resolve_ReturningAccountCreatedBeforeTheRecordExisted_IsUpgradedWhenGoogleNowVouchesForTheStoredEmail()
    {
        var existing = SeedGoogleAccount();
        existing.GoogleEmailAuthoritative.ShouldBeFalse();

        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.Returning);
        _identity.Store.Users.ShouldHaveSingleItem().GoogleEmailAuthoritative.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S6")]
    public async Task Resolve_ReturningAccountWhoseStoredEmailGoogleNoLongerVouchesFor_IsDowngraded()
    {
        var existing = SeedGoogleAccount();
        existing.GoogleEmailAuthoritative = true;

        var result = await ResolveAsync(authoritative: false);

        result.Outcome.ShouldBe(GoogleAccountOutcome.Returning);
        existing.GoogleEmailAuthoritative.ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("AC", "FEAT-003/US-5/S6")]
    public async Task Resolve_ReturningWithAnotherGoogleEmail_NeitherConfirmsNorRefutesTheStoredOne(bool storedFlag)
    {
        var existing = SeedGoogleAccount();
        existing.GoogleEmailAuthoritative = storedFlag;

        var result = await ResolveAsync(email: "someone.else@gmail.com", authoritative: true);

        result.EmailMatches.ShouldBeFalse();
        existing.GoogleEmailAuthoritative.ShouldBe(storedFlag);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S6")]
    public async Task Resolve_ReturningRecordOfAuthorityLosesARaceWithTheLoginGate_RunsAgainAndRecordsIt()
    {
        SeedGoogleAccount();
        _identity.Store.FailNextUpdateWithConcurrency = true;

        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.Returning);
        _identity.Transactions.Runs.ShouldBe(2);
        _identity.Store.Users.Single().GoogleEmailAuthoritative.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S6")]
    public async Task Resolve_ReturningWithUnchangedRecord_WritesNothing()
    {
        var existing = SeedGoogleAccount();
        existing.GoogleEmailAuthoritative = true;
        var concurrencyStamp = existing.ConcurrencyStamp;

        await ResolveAsync();

        existing.ConcurrencyStamp.ShouldBe(concurrencyStamp);
    }

    // ---- first-Admin bootstrap (D1) inside the same transaction ----

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public async Task Resolve_NewAccount_RunsTheBootstrapRuleWithTheStoredEmailTheGoogleEmailAndTheAuthority()
    {
        var result = await ResolveAsync();

        var user = _identity.Store.Users.Single();
        _bootstrap.Verify(rule => rule.EvaluateAsync(user.Id, Email, Email, true, It.IsAny<CancellationToken>()), Times.Once);
        result.Bootstrap.ShouldBeSameAs(BootstrapOutcome.NotApplicable);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public async Task Resolve_BootstrapApplied_IsReturnedForTheAuditAfterTheCommit()
    {
        _bootstrap
            .Setup(rule => rule.EvaluateAsync(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BootstrapOutcome.Applied);

        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.New);
        result.Bootstrap.Decision.ShouldBe(BootstrapDecision.Applied);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S2")]
    public async Task Resolve_LinkOfAPasswordAccount_RunsTheBootstrapRuleAfterTheLinkInTheSameTransaction()
    {
        var anna = await AddPasswordAccountAsync();
        SetupRevoke(anna.Id, 1);
        var order = new List<string>();
        _bootstrap
            .Setup(rule => rule.EvaluateAsync(anna.Id, Email, Email, true, It.IsAny<CancellationToken>()))
            .Callback(() => order.Add($"rule after link={_identity.Store.LoginsOf(anna.Id).Count == 1}, password removed={anna.PasswordHash is null}, runs={_identity.Transactions.Runs}"))
            .ReturnsAsync(BootstrapOutcome.Applied);

        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.Linked);
        result.Bootstrap.Decision.ShouldBe(BootstrapDecision.Applied);
        order.ShouldBe(["rule after link=True, password removed=True, runs=1"]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public async Task Resolve_ReturningAccount_RunsTheBootstrapRuleToo()
    {
        var existing = SeedGoogleAccount();

        await ResolveAsync();

        _bootstrap.Verify(rule => rule.EvaluateAsync(existing.Id, Email, Email, true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S5")]
    public async Task Resolve_ReturningAccountWithAnotherGoogleEmail_PassesTheStoredEmailSoTheRuleCanTellThemApart()
    {
        var existing = SeedGoogleAccount();

        await ResolveAsync(email: "owner@gmail.com");

        _bootstrap.Verify(rule => rule.EvaluateAsync(existing.Id, Email, "owner@gmail.com", true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S3")]
    public async Task Resolve_RefusalsAndConflicts_NeverRunTheBootstrapRule()
    {
        var anna = await AddPasswordAccountAsync("anna@outlook.com");
        await ResolveAsync(email: "anna@outlook.com", authoritative: false);
        SeedGoogleAccount(email: "ben@gmail.com", sub: OtherSub);
        await ResolveAsync(sub: "third-subject", email: "ben@gmail.com");
        await ResolveAsync(email: "not-an-email");

        _bootstrap.Verify(
            rule => rule.EvaluateAsync(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
        anna.PasswordHash.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public async Task Resolve_BootstrapRuleThatThrows_RollsTheNewAccountBackAndTheErrorSurfaces()
    {
        _bootstrap
            .Setup(rule => rule.EvaluateAsync(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database down"));

        await Should.ThrowAsync<InvalidOperationException>(() => ResolveAsync());

        _identity.Store.Users.ShouldBeEmpty();
    }

    // ---- link ----

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S1")]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Resolve_PasswordAccountWithTheVerifiedEmail_IsLinkedPasswordRemovedStampChangedAndEverySessionRevoked()
    {
        var anna = await AddPasswordAccountAsync();
        var stampBefore = anna.SecurityStamp;
        anna.AccessFailedCount = 3;
        SetupRevoke(anna.Id, 2);

        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.Linked);
        result.UserId.ShouldBe(anna.Id);
        result.PasswordRemoved.ShouldBeTrue();
        result.SessionsRevoked.ShouldBe(2);
        var stored = _identity.Store.Users.ShouldHaveSingleItem();
        stored.Id.ShouldBe(anna.Id);
        stored.PasswordHash.ShouldBeNull();
        stored.EmailConfirmed.ShouldBeTrue();
        stored.AccessFailedCount.ShouldBe(0);
        stored.LockoutEnd.ShouldBeNull();
        stored.SecurityStamp.ShouldNotBe(stampBefore);
        stored.Email.ShouldBe(Email);
        _identity.Store.LoginsOf(anna.Id).ShouldBe([("Google", Sub)]);
        _sessions.Verify(repository => repository.RevokeAllActiveSessionsAsync(anna.Id, RevocationReason.GoogleLinked, _now, It.IsAny<CancellationToken>()), Times.Once);
        _sessions.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Resolve_LinkWithoutAnyActiveSession_ReportsZeroRevoked()
    {
        var anna = await AddPasswordAccountAsync();
        SetupRevoke(anna.Id, 0);

        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.Linked);
        result.SessionsRevoked.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Resolve_LinkedAccountCanNoLongerVerifyAnyPassword()
    {
        var anna = await AddPasswordAccountAsync();
        SetupRevoke(anna.Id, 1);

        await ResolveAsync();

        (await _identity.UserManager.HasPasswordAsync(anna)).ShouldBeFalse();
        (await _identity.UserManager.CheckPasswordAsync(anna, Password)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S1")]
    public async Task Resolve_LinkOfALockedPasswordAccount_Succeeds()
    {
        var anna = await AddPasswordAccountAsync();
        anna.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);
        anna.AccessFailedCount = 5;
        SetupRevoke(anna.Id, 0);

        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.Linked);
        _identity.Store.Users.Single().LockoutEnd.ShouldBeNull();
        _identity.Store.Users.Single().AccessFailedCount.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S6")]
    public async Task Resolve_AccountStoredInAnotherCase_IsLinkedBecauseTheNormalisedEmailsAreEqual()
    {
        var anna = new AppUser
        {
            UserName = "Anna.K@Gmail.com",
            Email = "Anna.K@Gmail.com",
            NormalizedUserName = "ANNA.K@GMAIL.COM",
            NormalizedEmail = "ANNA.K@GMAIL.COM",
            SecurityStamp = Guid.NewGuid().ToString(),
            PasswordHash = "hash",
            LockoutEnabled = true,
        };
        _identity.Store.Seed(anna, RoleNames.User);
        SetupRevoke(anna.Id, 0);

        var result = await ResolveAsync(email: "anna.k@gmail.com");

        result.Outcome.ShouldBe(GoogleAccountOutcome.Linked);
        result.UserId.ShouldBe(anna.Id);
        _identity.Store.Users.ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S8")]
    public async Task Resolve_Link_NeverChangesTheRolesOfTheAccount()
    {
        var anna = await AddPasswordAccountAsync(role: RoleNames.Moderator);
        SetupRevoke(anna.Id, 0);

        await ResolveAsync();

        _identity.Store.RolesOf(anna.Id).ShouldBe([RoleNames.Moderator]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S7")]
    public async Task Resolve_Link_LeavesEveryOtherAccountAndItsSessionsUntouched()
    {
        var anna = await AddPasswordAccountAsync();
        var ben = await AddPasswordAccountAsync(email: "ben@gmail.com");
        var benHash = ben.PasswordHash;
        var benStamp = ben.SecurityStamp;
        SetupRevoke(anna.Id, 1);

        await ResolveAsync();

        ben.PasswordHash.ShouldBe(benHash);
        ben.SecurityStamp.ShouldBe(benStamp);
        _identity.Store.LoginsOf(ben.Id).ShouldBeEmpty();
        _sessions.Verify(repository => repository.RevokeAllActiveSessionsAsync(ben.Id, It.IsAny<RevocationReason>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S1")]
    public async Task Resolve_AfterTheLink_TheNextSignInIsAReturningOne()
    {
        var anna = await AddPasswordAccountAsync();
        SetupRevoke(anna.Id, 0);

        await ResolveAsync();
        var second = await ResolveAsync();

        second.Outcome.ShouldBe(GoogleAccountOutcome.Returning);
        second.UserId.ShouldBe(anna.Id);
        _sessions.Verify(repository => repository.RevokeAllActiveSessionsAsync(It.IsAny<Guid>(), It.IsAny<RevocationReason>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---- refusals ----

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S3")]
    public async Task Resolve_EmailOfAnAccountWithADifferentGoogleIdentity_IsASubjectConflictAndNothingChanges()
    {
        var anna = SeedGoogleAccount(sub: OtherSub);
        var stampBefore = anna.SecurityStamp;

        var result = await ResolveAsync(sub: Sub);

        result.Outcome.ShouldBe(GoogleAccountOutcome.SubjectConflict);
        result.UserId.ShouldBe(anna.Id);
        result.SignsIn.ShouldBeFalse();
        _identity.Store.Users.ShouldHaveSingleItem().SecurityStamp.ShouldBe(stampBefore);
        _identity.Store.LoginsOf(anna.Id).ShouldBe([("Google", OtherSub)]);
        _sessions.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S3")]
    public async Task Resolve_SubjectConflictOnAPasswordAndGoogleAccount_DoesNotRemoveItsPassword()
    {
        var anna = await AddPasswordAccountAsync();
        _identity.Store.SeedLogin(anna, "Google", OtherSub);
        var hash = anna.PasswordHash;

        var result = await ResolveAsync(sub: Sub);

        result.Outcome.ShouldBe(GoogleAccountOutcome.SubjectConflict);
        anna.PasswordHash.ShouldBe(hash);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task Resolve_NonAuthoritativeEmailMatchingAPasswordAccount_IsLinkNotAllowedAndNothingChanges()
    {
        var anna = await AddPasswordAccountAsync(email: "anna@outlook.com");
        var hash = anna.PasswordHash;
        var stamp = anna.SecurityStamp;

        var result = await ResolveAsync(email: "anna@outlook.com", authoritative: false);

        result.Outcome.ShouldBe(GoogleAccountOutcome.LinkNotAllowed);
        result.UserId.ShouldBe(anna.Id);
        result.SignsIn.ShouldBeFalse();
        anna.PasswordHash.ShouldBe(hash);
        anna.SecurityStamp.ShouldBe(stamp);
        anna.EmailConfirmed.ShouldBeFalse();
        _identity.Store.LoginsOf(anna.Id).ShouldBeEmpty();
        _identity.Store.Users.ShouldHaveSingleItem();
        _sessions.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task Resolve_AuthoritativeFlagFalseForAGmailLookingEmail_IsStillNotLinked()
    {
        // The flag decides, not the text of the email: the validator computes it from Google's claims.
        var anna = await AddPasswordAccountAsync();

        var result = await ResolveAsync(authoritative: false);

        result.Outcome.ShouldBe(GoogleAccountOutcome.LinkNotAllowed);
        anna.PasswordHash.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task Resolve_AccountFoundOnlyThroughTheCollation_IsLinkNotAllowedAndNothingChanges()
    {
        // SEC-F3-01: the database collation folds case and accents, so it can return an account whose stored email is not the
        // same address as the Google email. Only an exact match of the normalised addresses may be linked.
        var lookalike = new AppUser
        {
            UserName = "ànna.k@gmail.com",
            Email = "ànna.k@gmail.com",
            NormalizedUserName = "ANNA.K@GMAIL.COM",
            NormalizedEmail = "ANNA.K@GMAIL.COM",
            SecurityStamp = Guid.NewGuid().ToString(),
            PasswordHash = "hash",
            LockoutEnabled = true,
        };
        _identity.Store.Seed(lookalike, RoleNames.User);
        var stamp = lookalike.SecurityStamp;

        var result = await ResolveAsync(email: "anna.k@gmail.com");

        result.Outcome.ShouldBe(GoogleAccountOutcome.LinkNotAllowed);
        result.UserId.ShouldBe(lookalike.Id);
        lookalike.PasswordHash.ShouldBe("hash");
        lookalike.SecurityStamp.ShouldBe(stamp);
        _identity.Store.LoginsOf(lookalike.Id).ShouldBeEmpty();
        _identity.Store.Users.ShouldHaveSingleItem();
        _sessions.VerifyNoOtherCalls();
    }

    // ---- concurrency ----

    private void SimulateAConcurrentFirstSignIn()
    {
        // The winner commits "outside" the transaction of the loser: it is added after the loser's rollback.
        _identity.Transactions.AfterRollback = () => SeedGoogleAccount();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S5")]
    public async Task Resolve_ConcurrentFirstSignIn_UniqueViolationThenTheSecondRunFindsTheWinnersAccount()
    {
        _identity.Store.BeforeCreate = () =>
        {
            _identity.Store.BeforeCreate = null;
            throw new DbUpdateException("duplicate key", new InvalidOperationException("2627"));
        };
        SimulateAConcurrentFirstSignIn();

        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.Returning);
        _identity.Transactions.Runs.ShouldBe(2);
        _identity.Store.Users.ShouldHaveSingleItem();
        _identity.Store.LoginsOf(_identity.Store.Users.Single().Id).ShouldHaveSingleItem();
        _detector.Verify(detector => detector.IsUniqueViolation(It.IsAny<DbUpdateException>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S5")]
    public async Task Resolve_ConcurrentFirstSignInWhereIdentityNoticesTheWinner_RunsAgainAndEndsReturning()
    {
        var lookups = 0;
        _identity.Store.AfterEmailLookup = _ =>
        {
            if (++lookups == 1)
            {
                SeedGoogleAccount();
            }
        };
        SimulateAConcurrentFirstSignIn();

        var result = await ResolveAsync();

        // Attempt 1: the lookup saw nothing, the winner appeared, Identity's own duplicate check refused the create
        // (DuplicateEmail); attempt 2 finds the winner by its Google account id.
        result.Outcome.ShouldBe(GoogleAccountOutcome.Returning);
        _identity.Transactions.Runs.ShouldBe(2);
        _identity.Store.Users.ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S5")]
    public async Task Resolve_BothAttemptsLoseTheRace_IsAConflictNeverAnException()
    {
        _identity.Store.BeforeCreate = () => throw new DbUpdateException("duplicate key", new InvalidOperationException("2627"));

        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.Conflict);
        result.SignsIn.ShouldBeFalse();
        _identity.Transactions.Runs.ShouldBe(2);
        _identity.Store.Users.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S5")]
    public async Task Resolve_ConcurrencyException_IsHandledLikeAUniqueViolation()
    {
        _identity.Store.BeforeCreate = () =>
        {
            _identity.Store.BeforeCreate = null;
            throw new DbUpdateConcurrencyException("the row was changed");
        };
        SimulateAConcurrentFirstSignIn();

        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.Returning);
        _identity.Transactions.Runs.ShouldBe(2);
        _detector.Verify(detector => detector.IsUniqueViolation(It.IsAny<DbUpdateException>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S5")]
    public async Task Resolve_DatabaseErrorThatIsNotAUniqueViolation_IsNotSwallowed()
    {
        _detector.Setup(detector => detector.IsUniqueViolation(It.IsAny<DbUpdateException>())).Returns(false);
        _identity.Store.BeforeCreate = () => throw new DbUpdateException("deadlock", new InvalidOperationException("1205"));

        await Should.ThrowAsync<DbUpdateException>(() => ResolveAsync());

        _identity.Transactions.Runs.ShouldBe(1);
        _identity.Store.Users.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S5")]
    public async Task Resolve_LinkLosesToTheLoginGate_ConcurrencyFailureRunsTheAttemptAgainAndRevokesOnce()
    {
        var anna = await AddPasswordAccountAsync();
        SetupRevoke(anna.Id, 1);
        _identity.Store.FailNextUpdateWithConcurrency = true;

        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.Linked);
        _identity.Transactions.Runs.ShouldBe(2);
        _identity.Store.LoginsOf(anna.Id).ShouldHaveSingleItem();
        _sessions.Verify(repository => repository.RevokeAllActiveSessionsAsync(anna.Id, RevocationReason.GoogleLinked, _now, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S5")]
    public async Task Resolve_LinkHitsAUniqueViolation_IsRolledBackCompletelyAndRunAgain()
    {
        var anna = await AddPasswordAccountAsync();
        SetupRevoke(anna.Id, 1);
        _identity.Store.UpdateFailureOnce = new DbUpdateException("duplicate key", new InvalidOperationException("2601"));

        var result = await ResolveAsync();

        result.Outcome.ShouldBe(GoogleAccountOutcome.Linked);
        result.PasswordRemoved.ShouldBeTrue();
        _identity.Transactions.Runs.ShouldBe(2);
        _identity.Store.Users.Single().PasswordHash.ShouldBeNull();
        _identity.Store.LoginsOf(anna.Id).ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S5")]
    public async Task Resolve_FailedAttempt_DoesNotLeaveAHalfLinkedAccountBehind()
    {
        var anna = await AddPasswordAccountAsync();
        var hash = anna.PasswordHash;
        _identity.Store.UpdateFailureOnce = new DbUpdateException("duplicate key", new InvalidOperationException("2601"));
        _identity.Store.FailNextUpdateWithConcurrency = false;
        _sessions
            .Setup(repository => repository.RevokeAllActiveSessionsAsync(It.IsAny<Guid>(), It.IsAny<RevocationReason>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException());

        await Should.ThrowAsync<TimeoutException>(() => ResolveAsync());

        // The revoke failed on the second attempt: everything of that attempt was rolled back.
        var stored = _identity.Store.Users.Single();
        stored.PasswordHash.ShouldBe(hash);
        _identity.Store.LoginsOf(stored.Id).ShouldBeEmpty();
    }

    // ---- arguments ----

    [Theory]
    [InlineData(null, Email)]
    [InlineData("", Email)]
    [InlineData(Sub, null)]
    [InlineData(Sub, "")]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public async Task Resolve_EmptySubjectOrEmail_IsRefused(string? subject, string? email)
    {
        await Should.ThrowAsync<ArgumentException>(() => _service.ResolveAsync(subject!, email!, true, TestContext.Current.CancellationToken));
    }
}
