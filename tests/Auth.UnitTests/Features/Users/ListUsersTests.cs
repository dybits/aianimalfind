using System.Text.Json;
using Auth.Api.Features.Users;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Roles;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Auth.UnitTests.Features.Users;

/// <summary>The admin user lookup: request validation, the handler over a strict mock of the directory, and the shape of the response.</summary>
public sealed class ListUsersTests : IDisposable
{
    private static readonly Guid _admin = TestPrincipals.AdminId;

    private readonly ListUsersRequestValidator _validator = new();
    private readonly AuditHarness _harness = new();
    private readonly Mock<IUserDirectory> _directory = new(MockBehavior.Strict);

    public void Dispose() => _harness.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ListUsersHandler Handler() => new(_directory.Object, _harness.Audit);

    private static UserDirectoryItem Item(string email, bool password, bool google, StaffEligibility eligibility, params string[] roles) =>
        new(Guid.NewGuid(), email, roles, eligibility, password, google, new DateTimeOffset(2026, 10, 4, 12, 0, 0, TimeSpan.Zero));

    // ---- validator ----

    [Theory]
    [InlineData(null, null, null, null)]
    [InlineData("ben", null, null, null)]
    [InlineData("ben@", "Moderator", 1, 20)]
    [InlineData("BEN@GMAIL.COM", "Admin", 2, 50)]
    [InlineData(null, "User", 1000000, 1)]
    [Trait("AC", "FEAT-003/US-10/S1")]
    [Trait("AC", "FEAT-003/US-10/S2")]
    public void Validate_AcceptableRequests_AreValid(string? email, string? role, int? page, int? pageSize)
    {
        _validator.Validate(new ListUsersRequest(email, role, page, pageSize)).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("be", "email")]
    [InlineData("", "email")]
    [InlineData("  b ", "email")]
    [InlineData("   ", "email")]
    [Trait("AC", "FEAT-003/US-10/S3")]
    public void Validate_EmailShorterThanThreeCharacters_IsAFieldError(string email, string field)
    {
        var errors = FieldErrors(new ListUsersRequest(email, null, null, null));

        errors.ShouldContainKey(field);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S3")]
    public void Validate_EmailLongerThan254Characters_IsAFieldError()
    {
        FieldErrors(new ListUsersRequest(new string('a', 255), null, null, null)).ShouldContainKey("email");
        _validator.Validate(new ListUsersRequest(new string('a', 254), null, null, null)).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("SuperAdmin")]
    [InlineData("admin")]
    [InlineData("moderator")]
    [InlineData("")]
    [Trait("AC", "FEAT-003/US-10/S3")]
    public void Validate_UnknownRole_IsAFieldError(string role)
    {
        FieldErrors(new ListUsersRequest(null, role, null, null)).ShouldContainKey("role");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1000001)]
    [Trait("AC", "FEAT-003/US-10/S3")]
    public void Validate_PageOutsideTheRange_IsAFieldError(int page)
    {
        FieldErrors(new ListUsersRequest(null, null, page, null)).ShouldContainKey("page");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(51)]
    [InlineData(200)]
    [Trait("AC", "FEAT-003/US-10/S3")]
    public void Validate_PageSizeOutsideOneToFifty_IsAFieldError(int pageSize)
    {
        FieldErrors(new ListUsersRequest(null, null, null, pageSize)).ShouldContainKey("pageSize");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S3")]
    public void Validate_SeveralInvalidFields_AreAllReportedTogether()
    {
        var errors = FieldErrors(new ListUsersRequest("b", "Root", 0, 200));

        errors.Keys.ShouldBe(["email", "role", "page", "pageSize"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S1")]
    public void Request_Defaults_AreTwentyPerPageAndAtMostFifty()
    {
        ListUsersRequest.DefaultPageSize.ShouldBe(20);
        ListUsersRequest.MaxPageSize.ShouldBe(50);
        ListUsersRequest.MinEmailLength.ShouldBe(3);
    }

    private Dictionary<string, string[]> FieldErrors(ListUsersRequest request) =>
        _validator.Validate(request).Errors
            .GroupBy(failure => char.ToLowerInvariant(failure.PropertyName[0]) + failure.PropertyName[1..])
            .ToDictionary(group => group.Key, group => group.Select(failure => failure.ErrorMessage).ToArray());

    // ---- handler ----

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S1")]
    public async Task Handle_EmailPrefix_IsPassedNormalisedAndTheDefaultsApply()
    {
        UserDirectoryQuery? seen = null;
        _directory.Setup(directory => directory.SearchAsync(It.IsAny<UserDirectoryQuery>(), Token))
            .Callback<UserDirectoryQuery, CancellationToken>((query, _) => seen = query)
            .ReturnsAsync(new UserDirectoryPage([], 0));

        await Handler().HandleAsync(TestPrincipals.Admin(), new ListUsersRequest("  BEN@Gmail.Com ", null, null, null), Token);

        seen.ShouldBe(new UserDirectoryQuery("ben@gmail.com", null, 1, 20));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S1")]
    [Trait("AC", "FEAT-030/US-2/S1")]
    public async Task Handle_MatchingUsers_AreMappedWithRolesInOrderSignInMethodsAndTheStaffEligibility()
    {
        var google = Item("ben@gmail.com", password: false, google: true, eligibility: StaffEligibility.Eligible, RoleNames.Moderator, RoleNames.User);
        var both = Item("benita@outlook.com", password: true, google: true, eligibility: StaffEligibility.GoogleEmailNotAuthoritative, RoleNames.User);
        var password = Item("bernd@example.com", password: true, google: false, eligibility: StaffEligibility.EmailNotVerified, RoleNames.User);
        _directory.Setup(directory => directory.SearchAsync(It.IsAny<UserDirectoryQuery>(), Token)).ReturnsAsync(new UserDirectoryPage([google, both, password], 41));

        var result = await Handler().HandleAsync(TestPrincipals.Admin(), new ListUsersRequest("ben", null, 2, 3), Token);

        var page = result.Result.ShouldBeOfType<Ok<UserPageResponse>>().Value!;
        (page.Page, page.PageSize, page.Total).ShouldBe((2, 3, 41));
        page.Items.Select(item => item.Email).ShouldBe(["ben@gmail.com", "benita@outlook.com", "bernd@example.com"]);
        page.Items[0].Roles.ShouldBe(["User", "Moderator"]);
        page.Items[0].SignInMethods.ShouldBe(["google"]);
        page.Items[0].StaffEligibility.ShouldBe(StaffEligibility.Eligible);
        page.Items[1].SignInMethods.ShouldBe(["password", "google"]);
        page.Items[1].StaffEligibility.ShouldBe(StaffEligibility.GoogleEmailNotAuthoritative);
        page.Items[2].StaffEligibility.ShouldBe(StaffEligibility.EmailNotVerified);
        page.Items[2].SignInMethods.ShouldBe(["password"]);
        page.Items[0].Id.ShouldBe(google.Id);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S2")]
    public async Task Handle_RoleFilter_IsPassedToTheDirectory()
    {
        UserDirectoryQuery? seen = null;
        _directory.Setup(directory => directory.SearchAsync(It.IsAny<UserDirectoryQuery>(), Token))
            .Callback<UserDirectoryQuery, CancellationToken>((query, _) => seen = query)
            .ReturnsAsync(new UserDirectoryPage([], 0));

        await Handler().HandleAsync(TestPrincipals.Admin(), new ListUsersRequest(null, "Moderator", 1, 50), Token);

        seen.ShouldBe(new UserDirectoryQuery(null, "Moderator", 1, 50));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S4")]
    public async Task Handle_NothingMatches_Is200WithAnEmptyListAndTotalZero()
    {
        _directory.Setup(directory => directory.SearchAsync(It.IsAny<UserDirectoryQuery>(), Token)).ReturnsAsync(new UserDirectoryPage([], 0));

        var result = await Handler().HandleAsync(TestPrincipals.Admin(), new ListUsersRequest("zzz", null, null, null), Token);

        var page = result.Result.ShouldBeOfType<Ok<UserPageResponse>>().Value!;
        page.Items.ShouldBeEmpty();
        page.Total.ShouldBe(0);
    }

    [Theory]
    [InlineData(null, null, UserLookupFilter.None)]
    [InlineData("ben", null, UserLookupFilter.Email)]
    [InlineData(null, "Admin", UserLookupFilter.Role)]
    [InlineData("ben", "Admin", UserLookupFilter.EmailAndRole)]
    [Trait("AC", "FEAT-003/US-10/S6")]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public async Task Handle_EveryLookup_IsAuditedWithTheFilterKindAndTheResultCountButNeverTheTermOrTheList(string? email, string? role, UserLookupFilter kind)
    {
        _directory.Setup(directory => directory.SearchAsync(It.IsAny<UserDirectoryQuery>(), Token))
            .ReturnsAsync(new UserDirectoryPage([Item("ben@gmail.com", false, true, StaffEligibility.Eligible, RoleNames.User), Item("bea@gmail.com", false, true, StaffEligibility.Eligible, RoleNames.User)], 7));

        await Handler().HandleAsync(TestPrincipals.Admin(), new ListUsersRequest(email, role, null, null), Token);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1507);
        record.Message.ShouldContain($"ActorId={_admin}");
        record.Message.ShouldContain($"FilterKind={kind}");
        record.Message.ShouldContain("ResultCount=2");
        record.Message.ShouldNotContain("ben");
        record.Message.ShouldNotContain("bea@");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S5")]
    [Trait("AC", "FEAT-030/US-2/S2")]
    public async Task Handle_TokenWithoutAValidSubject_Is403AndNeverQueriesTheDirectory()
    {
        var result = await Handler().HandleAsync(TestPrincipals.WithoutSubject(), new ListUsersRequest(null, null, null, null), Token);

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(403);
        _directory.VerifyNoOtherCalls();
        _harness.AuditRecords.Single().Id.Id.ShouldBe(1504);
    }

    // ---- the response never carries secrets ----

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S1")]
    public void Responses_HaveNoPasswordHashSecurityStampLockoutOrTokenMember()
    {
        string[] forbidden = ["hash", "stamp", "lockout", "token", "secret", "accessfailed", "concurrency", "normalized"];
        var types = new[] { typeof(UserSummaryResponse), typeof(UserPageResponse), typeof(UserDirectoryItem), typeof(EfUserDirectory.Row) };

        foreach (var type in types)
        {
            foreach (var property in type.GetProperties())
            {
                forbidden.Any(word => property.Name.Contains(word, StringComparison.OrdinalIgnoreCase)).ShouldBeFalse($"{type.Name}.{property.Name}");
            }
        }

        JsonSerializer.Serialize(new UserSummaryResponse(Guid.NewGuid(), "a@b.c", ["User"], StaffEligibility.Eligible, ["google"], DateTimeOffset.UnixEpoch))
            .ShouldNotContain("Password", Case.Sensitive);
        typeof(UserSummaryResponse).GetProperties().Select(property => property.Name)
            .ShouldBe(["Id", "Email", "Roles", "StaffEligibility", "SignInMethods", "CreatedAt"]);
    }

    // ---- the directory queries, translated to SQL text without a database ----

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S1")]
    public void Directory_EmailPrefix_BecomesAnEscapedLikeOnTheUpperCasedNormalizedEmail()
    {
        using var db = Context();
        var directory = new EfUserDirectory(db, new UpperInvariantLookupNormalizer());

        var sql = directory.Matching(new UserDirectoryQuery("be%_[n@", null, 1, 20)).ToQueryString();

        sql.ShouldContain("[NormalizedEmail] LIKE");
        sql.ShouldContain("ESCAPE");
        sql.ShouldContain("BE");
        sql.ShouldNotContain("be%_[n@", Case.Sensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S2")]
    public void Directory_RoleFilter_GoesThroughTheUserRoleLinkAndTheRoleName()
    {
        using var db = Context();
        var directory = new EfUserDirectory(db, new UpperInvariantLookupNormalizer());

        var sql = directory.Matching(new UserDirectoryQuery(null, "Moderator", 1, 20)).ToQueryString();

        sql.ShouldContain("[auth].[UserRoles]");
        sql.ShouldContain("[auth].[Roles]");
        sql.ShouldContain("N'Moderator'");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S1")]
    public void Directory_Page_IsOrderedByEmailThenIdPagedAndProjectsOnlyTheListedColumns()
    {
        using var db = Context();
        var directory = new EfUserDirectory(db, new UpperInvariantLookupNormalizer());
        var query = new UserDirectoryQuery(null, null, 3, 20);

        var sql = directory.PageOf(directory.Matching(query), query).ToQueryString();

        sql.ShouldContain("ORDER BY [u].[NormalizedEmail], [u].[Id]");
        sql.ShouldContain("@p int = 40");
        sql.ShouldContain("@p1 int = 20");
        sql.ShouldContain("OFFSET @p ROWS FETCH NEXT @p1 ROWS ONLY");
        sql.ShouldContain("[EmailConfirmed]");
        sql.ShouldContain("[GoogleEmailAuthoritative]");
        sql.ShouldContain("[auth].[UserLogins]");
        sql.ShouldNotContain("[PasswordHash],"); // the hash itself is never selected, only whether it exists
        sql.ShouldNotContain("[SecurityStamp]");
        sql.ShouldNotContain("[LockoutEnd]");
        sql.ShouldNotContain("[ConcurrencyStamp]");
        sql.ShouldNotContain("[AccessFailedCount]");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S1")]
    public void Directory_NoFilter_HasNoWhereClause()
    {
        using var db = Context();
        var directory = new EfUserDirectory(db, new UpperInvariantLookupNormalizer());

        directory.Matching(new UserDirectoryQuery(null, null, 1, 20)).ToQueryString().ShouldNotContain("WHERE");
    }

    private static AuthDbContext Context() =>
        new(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(DesignTimeAuthDbContextFactory.PlaceholderConnectionString).Options);
}
