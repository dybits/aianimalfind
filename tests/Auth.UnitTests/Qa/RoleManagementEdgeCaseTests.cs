using System.Security.Claims;
using System.Text.RegularExpressions;
using Auth.Api.Features.Users;
using Auth.Api.Hosting;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Roles;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Qa;

/// <summary>
/// QA iteration 1 (PR B, roles). Hostile and boundary input against the role management rules: privilege escalation (self-grant,
/// unknown or look-alike role names, IDOR), the last-Admin rule under interleaved callers, the user lookup (paging bounds,
/// LIKE escaping, Unicode), the bootstrap guard and rule, and the hygiene of the audit trail. Everything runs over mocks or the
/// in-memory store; nothing touches a database, Azure or Google.
/// </summary>
public sealed class RoleManagementEdgeCaseTests : IDisposable
{
    private static readonly Guid _target = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private readonly AuditHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------- role names

    public static TheoryData<string> HostileRoleNames() =>
    [
        "Admin ",
        " Admin",
        "Admin\t",
        "Admin\0",
        "Admin\r\nINJECTED-AUDIT-LINE",
        "Moderator​",           // zero-width space
        "Аdmin",                // Cyrillic A
        "Modеrator",            // Cyrillic e
        "Ａdmin",                // full-width A
        "Admin,Moderator",
        "Admin;User",
        "Admin' OR 1=1--",
        "admin",
        "MODERATOR",
        "User",
        "Roles",
        "*",
        "../Admin",
        "%41dmin",                   // not decoded by the handler: the text is compared as it arrives
    ];

    [Theory]
    [MemberData(nameof(HostileRoleNames))]
    [Trait("AC", "FEAT-003/US-5/S4")]
    [Trait("AC", "FEAT-003/US-6/S6")]
    public async Task GrantAndRevoke_LookAlikeOrPaddedRoleNames_Are400OnTheRoleFieldNeverReachTheServiceAndNeverAppearInTheAudit(string role)
    {
        var service = new Mock<IRoleManagementService>(MockBehavior.Strict);
        var processor = new RoleChangeProcessor(service.Object, _harness.Audit);

        var grant = await new GrantRoleHandler(processor).HandleAsync(TestPrincipals.Admin(), _target, new GrantRoleRequest(role), Token);
        var revoke = await new RevokeRoleHandler(processor).HandleAsync(TestPrincipals.Admin(), _target, role, Token);

        foreach (var result in new[] { grant.Result, revoke.Result })
        {
            var problem = result.ShouldBeOfType<ValidationProblem>();
            problem.StatusCode.ShouldBe(400);
            problem.ProblemDetails.Errors.Keys.ShouldBe(["role"]);
            problem.ProblemDetails.Errors["role"].ShouldBe(["Role must be Moderator or Admin."], "a fixed message that never echoes the input");
        }

        service.VerifyNoOtherCalls();
        var messages = _harness.Logs.GetSnapshot().Select(record => record.Message).ToList();
        messages.Count.ShouldBe(2);
        messages.ShouldAllBe(message => message.Contains("Reason=InvalidRole"));
        messages.ShouldAllBe(message => !message.Contains("INJECTED") && !message.Contains('\n') && !message.Contains('\r') && !message.Contains('\0'));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S4")]
    public async Task Grant_AMegabyteRoleName_IsRejectedWithoutBeingLogged()
    {
        var service = new Mock<IRoleManagementService>(MockBehavior.Strict);
        var processor = new RoleChangeProcessor(service.Object, _harness.Audit);
        var huge = new string('A', 1_000_000);

        var result = await new GrantRoleHandler(processor).HandleAsync(TestPrincipals.Admin(), _target, new GrantRoleRequest(huge), Token);

        result.Result.ShouldBeOfType<ValidationProblem>();
        _harness.Logs.GetSnapshot().ShouldAllBe(record => record.Message.Length < 1_000);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S12")]
    public async Task Grant_SubjectOfTheTokenIsTheOnlyActor_AClaimNamedActorOrAnExtraSubIsIgnored()
    {
        // A second "sub" claim (a forged-looking token cannot exist after signature validation, but the handler must still not pick
        // another caller than the first subject) and extra claims named like request members.
        var service = new Mock<IRoleManagementService>(MockBehavior.Strict);
        service.Setup(s => s.GrantAsync(TestPrincipals.AdminId, _target, "Moderator", Token))
            .ReturnsAsync(RoleChangeResult.Forbidden());
        var identity = new ClaimsIdentity(
            [
                new Claim("sub", TestPrincipals.AdminId.ToString("D")),
                new Claim("sub", TestPrincipals.AnnaId.ToString("D")),
                new Claim("actor", TestPrincipals.AnnaId.ToString("D")),
                new Claim("role", "Admin"),
            ],
            "Bearer");
        var processor = new RoleChangeProcessor(service.Object, _harness.Audit);

        var result = await new GrantRoleHandler(processor).HandleAsync(new ClaimsPrincipal(identity), _target, new GrantRoleRequest("Moderator"), Token);

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(403);
        service.Verify(s => s.GrantAsync(TestPrincipals.AdminId, _target, "Moderator", Token), Times.Once);
    }

    // ---------------------------------------------------------------- service: escalation and IDOR

    private sealed class ServiceHarness
    {
        public Mock<IRoleMembershipRepository> Roles { get; } = new(MockBehavior.Strict);

        public Mock<IRefreshSessionRepository> Sessions { get; } = new(MockBehavior.Strict);

        public RecordingTransactionRunner Transactions { get; } = new();

        public RoleManagementService Service =>
            new(Roles.Object, Sessions.Object, Transactions, new FakeTimeProvider(new DateTimeOffset(2026, 10, 10, 9, 0, 0, TimeSpan.Zero)));

        public void LockAndActor(Guid actor, params string[] actorRoles)
        {
            Roles.Setup(r => r.AcquireRoleLockAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            Roles.Setup(r => r.GetRolesAsync(actor, It.IsAny<CancellationToken>())).ReturnsAsync(actorRoles);
        }
    }

    [Theory]
    [InlineData("User")]
    [InlineData("Moderator")]
    [InlineData("admin")]   // the stored role names are exact; a different spelling is not Admin
    [InlineData("ADMIN")]
    [InlineData("Admin ")]
    public async Task Grant_ActorWithoutTheExactAdminRole_IsForbiddenWhetherOrNotTheTargetExistsAndNothingIsRead(string actorRole)
    {
        var h = new ServiceHarness();
        h.LockAndActor(TestPrincipals.AnnaId, actorRole);

        var unknown = await h.Service.GrantAsync(TestPrincipals.AnnaId, Guid.NewGuid(), RoleNames.Admin, Token);
        var self = await h.Service.GrantAsync(TestPrincipals.AnnaId, TestPrincipals.AnnaId, RoleNames.Admin, Token);

        unknown.Outcome.ShouldBe(RoleChangeOutcome.Forbidden);
        self.Outcome.ShouldBe(RoleChangeOutcome.Forbidden);
        h.Transactions.Commits.ShouldBe(0);
        h.Roles.Verify(r => r.FindMemberAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        h.Roles.Verify(r => r.AddToRoleAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S10")]
    public async Task Revoke_ModeratorTryingToRemoveTheOnlyAdmin_IsForbiddenNotLastAdmin_SoTheStateOfTheAdminSetIsNotRevealed()
    {
        var h = new ServiceHarness();
        h.LockAndActor(TestPrincipals.ModeratorId, RoleNames.User, RoleNames.Moderator);

        var result = await h.Service.RevokeAsync(TestPrincipals.ModeratorId, TestPrincipals.AdminId, RoleNames.Admin, Token);

        result.Outcome.ShouldBe(RoleChangeOutcome.Forbidden);
        h.Roles.Verify(r => r.CountUsersInRoleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        h.Sessions.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S6")]
    public async Task Grant_ToAnAccountThatPredatesTheMigration_LooksLikeAnyIneligibleAccount_ThenBecomesGrantableAfterTheUpgradeOfThatFlag()
    {
        // GoogleEmailAuthoritative = 0 after the migration: refused with the same outcome as a password-only account, nothing written.
        var h = new ServiceHarness();
        var eligible = false;
        h.Roles.Setup(r => r.AcquireRoleLockAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        h.Roles.Setup(r => r.GetRolesAsync(TestPrincipals.AdminId, It.IsAny<CancellationToken>())).ReturnsAsync([RoleNames.User, RoleNames.Admin]);
        h.Roles.Setup(r => r.FindMemberAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync(new RoleMember(_target, "old@gmail.com"));
        h.Roles.Setup(r => r.GetRolesAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync([RoleNames.User]);
        h.Roles.Setup(r => r.GetStaffEligibilityAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync(() => eligible ? StaffEligibility.Eligible : StaffEligibility.EmailNotVerified);
        h.Roles.Setup(r => r.AddToRoleAsync(_target, RoleNames.Moderator, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var before = await h.Service.GrantAsync(TestPrincipals.AdminId, _target, RoleNames.Moderator, Token);
        eligible = true; // the returning Google sign-in recorded the authority
        var after = await h.Service.GrantAsync(TestPrincipals.AdminId, _target, RoleNames.Moderator, Token);

        before.Outcome.ShouldBe(RoleChangeOutcome.NotEligible);
        after.Outcome.ShouldBe(RoleChangeOutcome.Applied);
        h.Roles.Verify(r => r.AddToRoleAsync(_target, RoleNames.Moderator, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S7")]
    public async Task Grant_AlreadyHeldRoleToAnIneligibleAccount_IsANoOpAndNeverTheEligibilityConflict()
    {
        // A Moderator granted before D1 existed keeps the role; re-granting it is idempotent (200), not a retroactive 409.
        var h = new ServiceHarness();
        h.LockAndActor(TestPrincipals.AdminId, RoleNames.Admin);
        h.Roles.Setup(r => r.FindMemberAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync(new RoleMember(_target, "old@gmail.com"));
        h.Roles.Setup(r => r.GetRolesAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync([RoleNames.User, RoleNames.Moderator]);

        var result = await h.Service.GrantAsync(TestPrincipals.AdminId, _target, RoleNames.Moderator, Token);

        result.Outcome.ShouldBe(RoleChangeOutcome.NoOp);
        h.Roles.Verify(r => r.GetStaffEligibilityAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S2")]
    public async Task Revoke_AdminFromAnIneligibleAccount_StillWorks_ADemotionIsNeverBlockedByEligibility()
    {
        var h = new ServiceHarness();
        h.LockAndActor(TestPrincipals.AdminId, RoleNames.Admin);
        h.Roles.Setup(r => r.FindMemberAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync(new RoleMember(_target, "old@gmail.com"));
        h.Roles.SetupSequence(r => r.GetRolesAsync(_target, It.IsAny<CancellationToken>()))
            .ReturnsAsync([RoleNames.User, RoleNames.Admin])
            .ReturnsAsync([RoleNames.User]);
        h.Roles.Setup(r => r.CountUsersInRoleAsync(RoleNames.Admin, It.IsAny<CancellationToken>())).ReturnsAsync(2);
        h.Roles.Setup(r => r.RemoveFromRoleAsync(_target, RoleNames.Admin, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        h.Roles.Setup(r => r.UpdateSecurityStampAsync(_target, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        h.Sessions.Setup(s => s.RevokeAllActiveSessionsAsync(_target, RevocationReason.RoleRevoked, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var result = await h.Service.RevokeAsync(TestPrincipals.AdminId, _target, RoleNames.Admin, Token);

        result.Outcome.ShouldBe(RoleChangeOutcome.Applied);
        h.Roles.Verify(r => r.GetStaffEligibilityAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S4")]
    public async Task Revoke_ExceptionAfterTheRoleWasRemoved_RollsBackAndDoesNotReportSuccess()
    {
        // The security stamp write fails after the role removal: nothing may be committed (the operation throws through the runner).
        var h = new ServiceHarness();
        h.LockAndActor(TestPrincipals.AdminId, RoleNames.Admin);
        h.Roles.Setup(r => r.FindMemberAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync(new RoleMember(_target, "b@gmail.com"));
        h.Roles.Setup(r => r.GetRolesAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync([RoleNames.User, RoleNames.Moderator]);
        h.Roles.Setup(r => r.RemoveFromRoleAsync(_target, RoleNames.Moderator, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        h.Roles.Setup(r => r.UpdateSecurityStampAsync(_target, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("stamp write failed"));

        await Should.ThrowAsync<InvalidOperationException>(() => h.Service.RevokeAsync(TestPrincipals.AdminId, _target, RoleNames.Moderator, Token));

        h.Transactions.Commits.ShouldBe(0);
        h.Sessions.VerifyNoOtherCalls(); // the sessions are not revoked half way either: the error aborts the whole change
    }

    // ---------------------------------------------------------------- last Admin under interleaving

    /// <summary>
    /// Stands in for the database role lock: runs one transaction at a time, but yields inside it so that callers genuinely
    /// interleave at every await. The in-memory runner rolls back a failed operation.
    /// </summary>
    private sealed class SerialisingRunner(ITransactionRunner inner) : ITransactionRunner
    {
        private readonly object _sync = new();
        private Task _tail = Task.CompletedTask;

        public Task RunAsync(Func<CancellationToken, Task<bool>> operation, CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                var next = _tail.ContinueWith(
                    _ => inner.RunAsync(
                        async token =>
                        {
                            await Task.Yield();
                            return await operation(token);
                        },
                        cancellationToken),
                    CancellationToken.None,
                    TaskContinuationOptions.None,
                    TaskScheduler.Default).Unwrap();
                _tail = next.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                return next;
            }
        }
    }

    private static async Task<(TestIdentity Identity, RoleManagementService Service, InMemoryRoleMembershipRepository Roles, AppUser[] Admins)> WorldWithAdminsAsync(int count)
    {
        var identity = TestIdentity.Create();
        var roles = new InMemoryRoleMembershipRepository(identity.UserManager, identity.Store);
        var sessions = new InMemoryRefreshSessionRepository(id => identity.Store.Users.FirstOrDefault(user => user.Id == id)?.SecurityStamp);
        var service = new RoleManagementService(roles, sessions, new SerialisingRunner(identity.Transactions), new FakeTimeProvider());
        var admins = new List<AppUser>();
        for (var i = 0; i < count; i++)
        {
            var user = await identity.AddUserAsync($"admin{i}@gmail.com", "Sunny-Meadow-42");
            user.GoogleEmailAuthoritative = true;
            identity.Store.SeedLogin(user, "Google", "sub-" + i);
            await identity.UserManager.AddToRoleAsync(user, RoleNames.Admin);
            admins.Add(user);
        }

        return (identity, service, roles, [.. admins]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S5")]
    public async Task TwoAdminsDemotingEachOtherAtTheSameMoment_Repeated25Times_AlwaysLeaveExactlyOneAdmin()
    {
        for (var round = 0; round < 25; round++)
        {
            var (identity, service, roles, admins) = await WorldWithAdminsAsync(2);
            using (identity)
            {
                var results = await Task.WhenAll(
                    service.RevokeAsync(admins[0].Id, admins[1].Id, RoleNames.Admin, Token),
                    service.RevokeAsync(admins[1].Id, admins[0].Id, RoleNames.Admin, Token));

                (await roles.CountUsersInRoleAsync(RoleNames.Admin, Token)).ShouldBe(1, $"round {round}");
                results.Count(r => r.Outcome == RoleChangeOutcome.Applied).ShouldBe(1, $"round {round}");
                results.Single(r => r.Outcome != RoleChangeOutcome.Applied).Outcome
                    .ShouldBeOneOf(RoleChangeOutcome.Forbidden, RoleChangeOutcome.LastAdmin);
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S5")]
    public async Task ThreeAdminsRevokingInARingAndThemselves_AtTheSameMoment_NeverLeaveZeroAdmins()
    {
        for (var round = 0; round < 12; round++)
        {
            var (identity, service, roles, a) = await WorldWithAdminsAsync(3);
            using (identity)
            {
                var results = await Task.WhenAll(
                    service.RevokeAsync(a[0].Id, a[1].Id, RoleNames.Admin, Token),
                    service.RevokeAsync(a[1].Id, a[2].Id, RoleNames.Admin, Token),
                    service.RevokeAsync(a[2].Id, a[0].Id, RoleNames.Admin, Token),
                    service.RevokeAsync(a[0].Id, a[0].Id, RoleNames.Admin, Token),
                    service.RevokeAsync(a[1].Id, a[1].Id, RoleNames.Admin, Token),
                    service.RevokeAsync(a[2].Id, a[2].Id, RoleNames.Admin, Token));

                (await roles.CountUsersInRoleAsync(RoleNames.Admin, Token)).ShouldBeGreaterThanOrEqualTo(1, $"round {round}");
                results.ShouldAllBe(r => r.Outcome == RoleChangeOutcome.Applied || r.Outcome == RoleChangeOutcome.Forbidden
                    || r.Outcome == RoleChangeOutcome.LastAdmin || r.Outcome == RoleChangeOutcome.NoOp);
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S5")]
    public async Task ADemotedAdmin_WhoseRequestWasAlreadyPastThePolicy_CannotGrantAdminToAnotherAccount()
    {
        // The window between "policy said Admin" and "the write": U1 is demoted by U2 first (serialised), then U1's grant runs.
        var (identity, service, roles, admins) = await WorldWithAdminsAsync(2);
        using (identity)
        {
            var friend = await identity.AddUserAsync("friend@gmail.com", "Sunny-Meadow-42");
            friend.GoogleEmailAuthoritative = true;
            identity.Store.SeedLogin(friend, "Google", "sub-friend");

            var demotion = await service.RevokeAsync(admins[1].Id, admins[0].Id, RoleNames.Admin, Token);
            var lateGrant = await service.GrantAsync(admins[0].Id, friend.Id, RoleNames.Admin, Token);

            demotion.Outcome.ShouldBe(RoleChangeOutcome.Applied);
            lateGrant.Outcome.ShouldBe(RoleChangeOutcome.Forbidden);
            identity.Store.RolesOf(friend.Id).ShouldNotContain(RoleNames.Admin);
            (await roles.CountUsersInRoleAsync(RoleNames.Admin, Token)).ShouldBe(1);
        }
    }

    // ---------------------------------------------------------------- user lookup

    private static AuthDbContext Context() =>
        new(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(DesignTimeAuthDbContextFactory.PlaceholderConnectionString).Options);

    [Theory]
    [InlineData("be%_[n@", @"BE\%\_\[N@%")]
    [InlineData("%%%", @"\%\%\%%")]
    [InlineData("___", @"\_\_\_%")]
    [InlineData("[a-z]", @"\[A-Z]%")]
    [InlineData(@"a\b", @"A\\B%")]
    [Trait("AC", "FEAT-003/US-10/S2")]
    public void Directory_WildcardCharactersInTheEmailPrefix_AreEscapedSoTheyMatchLiterallyAndNeverAsPatterns(string term, string expectedPattern)
    {
        using var db = Context();
        var directory = new EfUserDirectory(db, new UpperInvariantLookupNormalizer());

        var sql = directory.Matching(new UserDirectoryQuery(term, null, 1, 20)).ToQueryString();

        sql.ShouldContain("= N'" + expectedPattern + "'", Case.Sensitive); // anchored at the start: no leading wildcard
        sql.ShouldContain("ESCAPE N'\\'");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S2")]
    public void Directory_QuoteAndSqlInTheEmailPrefix_StayInsideAParameterValue()
    {
        using var db = Context();
        var directory = new EfUserDirectory(db, new UpperInvariantLookupNormalizer());

        var sql = directory.PageOf(directory.Matching(new UserDirectoryQuery("x'; DROP TABLE auth.Users;--", "Admin", 1, 20)), new UserDirectoryQuery(null, null, 1, 20)).ToQueryString();

        // Everything before the statement is the parameter declaration; the executable text must not contain the term.
        var statement = sql[sql.IndexOf("SELECT", StringComparison.Ordinal)..];
        statement.ShouldNotContain("DROP", Case.Insensitive);
        statement.ShouldNotContain("x';", Case.Insensitive);
    }

    [Theory]
    [InlineData(1, 1, 0, 1)]
    [InlineData(1, 50, 0, 50)]
    [InlineData(2, 50, 50, 50)]
    [InlineData(1_000_000, 50, 49_999_950, 50)]   // the largest allowed page: far from int overflow
    [Trait("AC", "FEAT-003/US-10/S3")]
    public void Directory_PagingArithmetic_AtTheBoundsStaysInsideInt32(int page, int pageSize, int expectedOffset, int expectedFetch)
    {
        using var db = Context();
        var directory = new EfUserDirectory(db, new UpperInvariantLookupNormalizer());
        var query = new UserDirectoryQuery(null, null, page, pageSize);

        var sql = directory.PageOf(directory.Matching(query), query).ToQueryString();

        sql.ShouldContain($"@p int = {expectedOffset}");
        sql.ShouldContain(expectedFetch == expectedOffset ? "OFFSET @p ROWS FETCH NEXT @p ROWS ONLY" : $"@p1 int = {expectedFetch}");
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1_000_001)]
    [InlineData(int.MaxValue)]
    [Trait("AC", "FEAT-003/US-10/S3")]
    public void Validator_PageOutsideTheBounds_IsRejectedBeforeAnyMultiplicationCouldOverflow(int page)
    {
        var result = new ListUsersRequestValidator().Validate(new ListUsersRequest(null, null, page, null));

        result.IsValid.ShouldBeFalse();
        result.Errors.Select(e => e.PropertyName).ShouldBe(["Page"], "reported under the name the API documents");
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(51)]
    [InlineData(int.MaxValue)]
    [Trait("AC", "FEAT-003/US-10/S3")]
    public void Validator_PageSizeOutsideTheBounds_IsRejected(int pageSize)
    {
        new ListUsersRequestValidator().Validate(new ListUsersRequest(null, null, null, pageSize)).IsValid.ShouldBeFalse();
    }

    public static TheoryData<string, bool> UnicodePrefixes() => new()
    {
        { "ben", true },
        { "ｂｅｎ", true },                       // full-width "ben" folds to three characters
        { "🐶🐶🐶", true },    // three dog emoji (six UTF-16 units)
        { "ÄÖÜ", true },                       // umlauts
        { "ab", false },
        { "ｂｅ", false },                            // two full-width letters fold to two
        { "  b  ", false },                                   // padding does not count
        { "́́", false },                            // two bare combining marks
        { new string('a', 254), true },
        { new string('a', 255), false },
        { string.Concat(Enumerable.Repeat("ﬁ", 130)), false }, // 130 ligatures fold to 260 characters
    };

    [Theory]
    [MemberData(nameof(UnicodePrefixes))]
    [Trait("AC", "FEAT-003/US-10/S3")]
    public void Validator_EmailPrefix_IsMeasuredAfterTheSameFoldingAsEmails(string term, bool valid)
    {
        new ListUsersRequestValidator().Validate(new ListUsersRequest(term, null, null, null)).IsValid.ShouldBe(valid);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S2")]
    public async Task Handle_PrefixOfOnlyWildcards_ReachesTheDirectoryUnchangedAsLiteralTextForTheDirectoryToEscape()
    {
        var directory = new Mock<IUserDirectory>(MockBehavior.Strict);
        UserDirectoryQuery? seen = null;
        directory.Setup(d => d.SearchAsync(It.IsAny<UserDirectoryQuery>(), Token))
            .Callback<UserDirectoryQuery, CancellationToken>((query, _) => seen = query)
            .ReturnsAsync(new UserDirectoryPage([], 0));

        var result = await new ListUsersHandler(directory.Object, _harness.Audit)
            .HandleAsync(TestPrincipals.Admin(), new ListUsersRequest("%_%", null, null, null), Token);

        result.Result.ShouldBeOfType<Ok<UserPageResponse>>();
        seen.ShouldNotBeNull().EmailPrefix.ShouldBe("%_%");
        _harness.AuditRecords.Single().Message.ShouldNotContain("%_%");
    }

    // ---------------------------------------------------------------- bootstrap guard and rule

    private static MemoryStream Json(string json) => new(System.Text.Encoding.UTF8.GetBytes(json));

    private sealed class UnknownProvider : ConfigurationProvider
    {
        public UnknownProvider(string key) => Data[key] = "x";
    }

    private sealed class UnknownSource(string key) : IConfigurationSource
    {
        public IConfigurationProvider Build(IConfigurationBuilder builder) => new UnknownProvider(key);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Guard_AnUnknownProviderTypeHoldingTheKey_FailsNamingTheTypeAndNeverTheValue()
    {
        var configuration = new ConfigurationBuilder().Add(new UnknownSource(BootstrapAdminOptions.ConfigurationKey)).Build();

        var failure = Should.Throw<StartupConfigurationException>(() => BootstrapSourceGuard.Ensure(configuration));

        failure.Message.ShouldContain(nameof(UnknownProvider));
        failure.Message.ShouldContain(BootstrapAdminOptions.ConfigurationKey);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Guard_AFileHoldingOnlyOtherRoleManagementKeys_IsNotAFalsePositive()
    {
        var json = Json("{ \"RoleManagement\": { \"Other\": \"1\" }, \"RateLimiting\": { \"RoleManagement\": { \"PermitLimit\": 30 } } }");
        var configuration = new ConfigurationBuilder().AddJsonStream(json).Build();

        Should.NotThrow(() => BootstrapSourceGuard.Ensure(configuration));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Guard_TheKeyInTheEnvironmentAndInAFile_StillFailsBecauseOfTheFile()
    {
        var json = Json("{ \"RoleManagement\": { \"BootstrapAdminEmail\": \"\" } }");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [BootstrapAdminOptions.ConfigurationKey] = "owner@gmail.com" })
            .AddJsonStream(json)
            .Build();

        Should.Throw<StartupConfigurationException>(() => BootstrapSourceGuard.Ensure(configuration));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [Trait("AC", "FEAT-003/US-7/S6")]
    public async Task Bootstrap_EmptyOrBlankValueFromTheEnvironment_TurnsItOffAndNeverMatchesAnyAccount(string? value)
    {
        var options = new BootstrapAdminOptions { BootstrapAdminEmail = value };
        var roles = new Mock<IRoleMembershipRepository>(MockBehavior.Strict);
        var rule = new BootstrapAdminRule(Options.Create(options), roles.Object);

        options.NormalizedEmail.ShouldBeNull();
        new BootstrapAdminOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
        (await rule.EvaluateAsync(Guid.NewGuid(), "", "x@gmail.com", true, Token)).ShouldBe(BootstrapOutcome.NotApplicable);
        roles.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("o.wner@gmail.com")]       // Gmail ignores dots, we compare as given
    [InlineData("owner+admin@gmail.com")]
    [InlineData("owner@googlemail.com")]
    [InlineData("owner@gmail.com.evil.test")]
    [InlineData("0wner@gmail.com")]
    [InlineData("owner@gmail.co")]
    [Trait("AC", "FEAT-003/US-7/S5")]
    public async Task Bootstrap_AddressesThatMerelyLookLikeTheOwner_DoNotBecomeAdminAndTouchNoDatabase(string lookalike)
    {
        var roles = new Mock<IRoleMembershipRepository>(MockBehavior.Strict);
        var rule = new BootstrapAdminRule(Options.Create(new BootstrapAdminOptions { BootstrapAdminEmail = "Owner@Gmail.com" }), roles.Object);

        var outcome = await rule.EvaluateAsync(Guid.NewGuid(), lookalike, lookalike, true, Token);

        outcome.ShouldBe(BootstrapOutcome.NotApplicable);
        roles.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("a@b@c")]
    [InlineData("@gmail.com")]
    [InlineData("owner@")]
    [InlineData("own er@gmail.com")]
    [InlineData("owner@gmail.com\n")]
    [InlineData("owner​@gmail.com")]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void BootstrapOptions_MalformedAddress_FailsStartWithAMessageThatDoesNotContainTheValue(string value)
    {
        var result = new BootstrapAdminOptionsValidator().Validate(null, new BootstrapAdminOptions { BootstrapAdminEmail = value });

        // A trailing newline is trimmed by the normaliser and is therefore fine; every other case must fail.
        if (value.TrimEnd() == "owner@gmail.com")
        {
            result.Succeeded.ShouldBeTrue();
            return;
        }

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldNotContain(value.Trim());
        result.FailureMessage.ShouldContain(BootstrapAdminOptions.ConfigurationKey);
    }

    // ---------------------------------------------------------------- audit hygiene

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S2")]
    public async Task EveryRoleOutcome_WritesOnlyMaskedEmailsNoTokensAndSingleLineEntries()
    {
        var emailLike = new Regex(@"[^\s=,;]+@[^\s,;]+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var service = new Mock<IRoleManagementService>(MockBehavior.Loose);
        var processor = new RoleChangeProcessor(service.Object, _harness.Audit);
        var grant = new GrantRoleHandler(processor);
        var revoke = new RevokeRoleHandler(processor);
        const string email = "private.person@gmail.com";
        RoleChangeResult[] results =
        [
            RoleChangeResult.Applied(email, 2).WithRoles([RoleNames.User]),
            RoleChangeResult.NoOp(email).WithRoles([RoleNames.User]),
            RoleChangeResult.Forbidden(),
            RoleChangeResult.NotFound(),
            RoleChangeResult.LastAdmin(email),
            RoleChangeResult.NotEligible(email, StaffEligibility.EmailNotVerified),
            RoleChangeResult.LockTimeout(),
        ];

        foreach (var result in results)
        {
            service.Setup(s => s.GrantAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(result);
            service.Setup(s => s.RevokeAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(result);
            await grant.HandleAsync(TestPrincipals.Admin(), _target, new GrantRoleRequest("Admin"), Token);
            await revoke.HandleAsync(TestPrincipals.Admin(), _target, "Moderator", Token);
        }

        await grant.HandleAsync(TestPrincipals.WithoutSubject(), _target, new GrantRoleRequest("Admin"), Token);
        await grant.HandleAsync(TestPrincipals.Admin(), _target, new GrantRoleRequest("eyJhbGciOiJIUzI1NiJ9.e30.sig"), Token);

        var records = _harness.Logs.GetSnapshot();
        records.Count.ShouldBeGreaterThan(8);
        foreach (var record in records)
        {
            record.Message.ShouldNotContain("private.person");
            record.Message.ShouldNotContain("eyJ");
            record.Message.ShouldNotContain("Bearer");
            record.Message.ShouldNotContain('\n');
            foreach (System.Text.RegularExpressions.Match match in emailLike.Matches(record.Message))
            {
                match.Value.ShouldContain("***@", customMessage: "only masked addresses may be logged: " + record.Message);
            }
        }
    }
}
