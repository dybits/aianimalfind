using System.Globalization;
using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Time.Testing;

namespace AIAnimalFind.Web.UnitTests.Auth;

public sealed class SessionTicketFactoryTests
{
    private static readonly DateTimeOffset _now = new(2026, 10, 12, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid _userId = Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");

    private static readonly string[] _allRoles = ["User", "Moderator", "Admin"];

    private readonly FakeTimeProvider _time = new(_now);

    private SessionTicketFactory Factory() => new(_time);

    private static AuthTokenPair Tokens() => new("AT-1", "RT-1", 900, 14 * 24 * 3600);

    private static AuthMe Me(params string[] roles) => new(_userId, "anna.k@example.com", roles);

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S1")]
    public void Create_Ticket_HasExactlyTheDocumentedClaims()
    {
        var ticket = Factory().Create(Tokens(), Me("User"), _now.AddDays(14));

        var claims = ticket.Principal.Claims.Select(c => (c.Type, c.Value)).ToList();
        claims.Count.ShouldBe(5);
        claims.ShouldContain(("sub", _userId.ToString("D", CultureInfo.InvariantCulture)));
        claims.ShouldContain(("email", "anna.k@example.com"));
        claims.ShouldContain(("role", "User"));
        claims.Single(c => c.Type == "sid").Value.Length.ShouldBe(22);
        claims.ShouldContain(("email_verified", "false"));
        claims.Select(c => c.Type).Distinct().Order().ShouldBe(["email", "email_verified", "role", "sid", "sub"]);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-5/S2")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void Create_Roles_AreOneClaimEach(int count)
    {
        var roles = _allRoles.Take(count).ToArray();

        var ticket = Factory().Create(Tokens(), Me(roles), _now.AddDays(14));

        ticket.Principal.FindAll("role").Select(c => c.Value).ShouldBe(roles);
        foreach (var role in roles)
        {
            ticket.Principal.IsInRole(role).ShouldBeTrue();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S1")]
    public void Create_Identity_UsesEmailAsNameAndRoleClaimTypeAndTheSessionScheme()
    {
        var identity = Factory().Create(Tokens(), Me("Admin"), _now.AddDays(14)).Principal.Identity.ShouldBeOfType<ClaimsIdentity>();

        identity.IsAuthenticated.ShouldBeTrue();
        identity.AuthenticationType.ShouldBe(SessionCookie.Scheme);
        identity.Name.ShouldBe("anna.k@example.com");
        identity.RoleClaimType.ShouldBe("role");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S1")]
    public void Create_SessionIds_AreUniqueBase64Url()
    {
        var factory = Factory();

        var ids = Enumerable.Range(0, 50)
            .Select(_ => factory.Create(Tokens(), Me("User"), _now.AddDays(14)).Principal.FindFirst("sid")!.Value)
            .ToList();

        ids.Distinct().Count().ShouldBe(50);
        ids.ShouldAllBe(id => IsBase64Url(id));
    }

    private static bool IsBase64Url(string id)
    {
        return id.Length == 22 && id.All(IsBase64UrlCharacter);
    }

    private static bool IsBase64UrlCharacter(char c)
    {
        return char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_';
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S2")]
    public void Create_Properties_ArePersistentWithTheAbsoluteEndAndIssuedFromTheClock()
    {
        var end = _now.AddDays(14);

        var properties = Factory().Create(Tokens(), Me("User"), end).Properties;

        properties.IsPersistent.ShouldBeTrue();
        properties.AllowRefresh.ShouldBe(true);
        properties.IssuedUtc.ShouldBe(_now);
        properties.ExpiresUtc.ShouldBe(end);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S1")]
    public void Create_Tokens_AreStoredUnderTheDocumentedNames()
    {
        var properties = Factory().Create(Tokens(), Me("User"), _now.AddDays(14)).Properties;

        properties.GetTokenValue("access_token").ShouldBe("AT-1");
        properties.GetTokenValue("refresh_token").ShouldBe("RT-1");
        DateTimeOffset.Parse(properties.GetTokenValue("access_token_expires_at")!, CultureInfo.InvariantCulture).ShouldBe(_now.AddSeconds(900));
        properties.GetTokens().Count().ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S2")]
    public void AbsoluteEnd_IsNowPlusTheSessionSecondsOfAuth()
    {
        var end = Factory().AbsoluteEnd(Tokens());

        end.ShouldBe(_now.AddDays(14));
        _time.Advance(TimeSpan.FromHours(1));
        Factory().AbsoluteEnd(Tokens()).ShouldBe(_now.AddHours(1).AddDays(14));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S1")]
    public void Create_TicketHasNoSignInMethodClaim()
    {
        var ticket = Factory().Create(Tokens(), Me("User"), _now.AddDays(14));

        ticket.Principal.Claims.Select(c => c.Type).ShouldNotContain(t => t.Contains("method", StringComparison.OrdinalIgnoreCase));
        typeof(SessionTicketFactory).GetMethod(nameof(SessionTicketFactory.Create))!.GetParameters()
            .Select(p => p.ParameterType).ShouldBe([typeof(AuthTokenPair), typeof(AuthMe), typeof(DateTimeOffset)]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S1")]
    public void Create_NullArguments_Throw()
    {
        Should.Throw<ArgumentNullException>(() => Factory().Create(null!, Me(), _now));
        Should.Throw<ArgumentNullException>(() => Factory().Create(Tokens(), null!, _now));
        Should.Throw<ArgumentNullException>(() => Factory().AbsoluteEnd(null!));
        Should.Throw<ArgumentException>(() => SessionTicketFactory.CreatePrincipal(Me(), ""));
    }
}

public sealed class EmailMaskTests
{
    [Theory]
    [Trait("AC", "FEAT-004/US-8/S5")]
    [InlineData("anna.k@example.com", "a***@example.com")]
    [InlineData("  Anna@Example.com ", "A***@Example.com")]
    [InlineData("a@b.co", "a***@b.co")]
    public void Mask_Address_KeepsFirstCharacterAndDomain(string email, string expected)
    {
        EmailMask.Mask(email).ShouldBe(expected);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S5")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no-at-sign")]
    [InlineData("@example.com")]
    [InlineData("anna@")]
    public void Mask_NotAnAddress_IsAllMask(string? email)
    {
        EmailMask.Mask(email).ShouldBe("***");
    }
}
