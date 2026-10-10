using System.Security.Claims;
using Auth.Infrastructure.Identity;

namespace Auth.UnitTests.TestSupport;

/// <summary>Callers for authorization tests: anonymous, User, another User, Moderator and Admin.</summary>
internal static class TestPrincipals
{
    public static readonly Guid AnnaId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid BenId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid ModeratorId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    public static readonly Guid AdminId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public static ClaimsPrincipal Anonymous() => new(new ClaimsIdentity());

    public static ClaimsPrincipal User(Guid? id = null, string email = "anna.k@example.com") =>
        Authenticated(id ?? AnnaId, email, RoleNames.User);

    public static ClaimsPrincipal OtherUser() => Authenticated(BenId, "ben@example.com", RoleNames.User);

    public static ClaimsPrincipal Moderator() => Authenticated(ModeratorId, "mo@example.com", RoleNames.Moderator);

    public static ClaimsPrincipal Admin() => Authenticated(AdminId, "ad@example.com", RoleNames.Admin);

    /// <summary>A principal that is authenticated but has no <c>sub</c> claim.</summary>
    public static ClaimsPrincipal WithoutSubject() => new(new ClaimsIdentity([new Claim("email", "x@example.com")], "Bearer"));

    public static ClaimsPrincipal Authenticated(Guid id, string email, params string[] roles)
    {
        var claims = new List<Claim> { new("sub", id.ToString("D")), new("email", email) };
        claims.AddRange(roles.Select(role => new Claim("role", role)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer", nameType: "sub", roleType: "role"));
    }

    /// <summary>
    /// A "database" in which the four signed-in callers hold exactly the roles their tokens claim (the normal case: nothing changed
    /// since the token was issued).
    /// </summary>
    public static FakeCurrentRoleReader DatabaseMatchingTheTokens() => new FakeCurrentRoleReader()
        .Set(AnnaId, RoleNames.User)
        .Set(BenId, RoleNames.User)
        .Set(ModeratorId, RoleNames.Moderator)
        .Set(AdminId, RoleNames.Admin);

    public static IEnumerable<(string Name, ClaimsPrincipal Principal)> All() =>
    [
        ("anonymous", Anonymous()),
        ("user", User()),
        ("other user", OtherUser()),
        ("moderator", Moderator()),
        ("admin", Admin()),
    ];
}
