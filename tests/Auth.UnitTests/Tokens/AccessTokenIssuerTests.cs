using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Auth.UnitTests.Tokens;

public sealed class AccessTokenIssuerTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 10, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly ConfigurationSigningKeyProvider _keys = TestSigningKeys.Provider();
    private readonly FakeTimeProvider _time = new(_now);

    public void Dispose() => _keys.Dispose();

    private static AppUser Anna() => new() { Id = TestPrincipals.AnnaId, Email = "anna.k@example.com", UserName = "anna.k@example.com", PasswordHash = "hash-must-not-leak", SecurityStamp = "stamp" };

    private AccessToken Issue(AppUser user, params string[] roles) =>
        new AccessTokenIssuer(Options.Create(TestSigningKeys.Options()), _keys, _time).Issue(user, roles);

    [Fact]
    [Trait("AC", "US-5/S1")]
    public void Issue_User_HasUserIdEmailRoleIssuerAudienceAndFifteenMinuteLifetime()
    {
        var token = Issue(Anna(), RoleNames.User);

        var jwt = new JsonWebToken(token.Value);
        jwt.Subject.ShouldBe(TestPrincipals.AnnaId.ToString("D"));
        jwt.GetPayloadValue<string>("email").ShouldBe("anna.k@example.com");
        jwt.Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value).ShouldBe(["User"]);
        jwt.Issuer.ShouldBe(TestSigningKeys.Issuer);
        jwt.Audiences.ShouldBe(["aianimalfind-api"]);
        new DateTimeOffset(jwt.IssuedAt).ShouldBe(_now);
        new DateTimeOffset(jwt.ValidFrom).ShouldBe(_now);
        new DateTimeOffset(jwt.ValidTo).ShouldBe(_now.AddMinutes(15));
        token.ExpiresInSeconds.ShouldBe(900);
    }

    [Fact]
    [Trait("AC", "US-12/S1")]
    public void Issue_User_HeaderIsRs256AccessTokenTypeWithTheKeyId()
    {
        var jwt = new JsonWebToken(Issue(Anna(), RoleNames.User).Value);

        jwt.Alg.ShouldBe("RS256");
        jwt.Typ.ShouldBe("at+jwt");
        jwt.Kid.ShouldBe(_keys.KeyId);
    }

    [Fact]
    [Trait("AC", "US-9/S2")]
    public void Issue_SeveralRoles_AddsOneRoleClaimPerRole()
    {
        var jwt = new JsonWebToken(Issue(Anna(), RoleNames.User, RoleNames.Moderator).Value);

        jwt.Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value).ShouldBe(["User", "Moderator"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "US-5/S1")]
    public void Issue_User_PayloadContainsOnlyTheDocumentedClaimsAndNoPasswordData()
    {
        var token = Issue(Anna(), RoleNames.User);

        var jwt = new JsonWebToken(token.Value);
        var names = jwt.Claims.Select(claim => claim.Type).Distinct().ToList();

        names.ShouldBe(["iss", "aud", "sub", "email", "email_verified", "jti", "role", "iat", "nbf", "exp"], ignoreOrder: true);
        token.Value.ShouldNotContain("hash-must-not-leak");
        Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Decode(token.Value.Split('.')[1]).ShouldNotContain("hash-must-not-leak");
    }

    [Fact]
    [Trait("AC", "US-5/S1")]
    public void Issue_CalledTwice_GivesDifferentTokenIds()
    {
        var first = new JsonWebToken(Issue(Anna(), RoleNames.User).Value);
        var second = new JsonWebToken(Issue(Anna(), RoleNames.User).Value);

        first.Id.ShouldNotBe(second.Id);
    }

    [Fact]
    [Trait("AC", "US-5/S1")]
    public void Issue_ConfiguredLifetime_IsUsed()
    {
        var options = TestSigningKeys.Options();
        options.AccessTokenLifetime = TimeSpan.FromMinutes(5);

        var token = new AccessTokenIssuer(Options.Create(options), _keys, _time).Issue(Anna(), [RoleNames.User]);

        new DateTimeOffset(new JsonWebToken(token.Value).ValidTo).ShouldBe(_now.AddMinutes(5));
        token.ExpiresInSeconds.ShouldBe(300);
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-4/S7")]
    [InlineData(true)]
    [InlineData(false)]
    public void Issue_EmailVerifiedClaim_IsAJsonBooleanThatMirrorsEmailConfirmed_AndAppearsOnce(bool confirmed)
    {
        var user = Anna();
        user.EmailConfirmed = confirmed;

        var token = Issue(user, RoleNames.User).Value;

        var jwt = new JsonWebToken(token);
        jwt.Claims.Count(claim => claim.Type == "email_verified").ShouldBe(1);
        jwt.GetPayloadValue<bool>("email_verified").ShouldBe(confirmed);
        var payload = Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Decode(token.Split('.')[1]);
        payload.ShouldContain(confirmed ? "\"email_verified\":true" : "\"email_verified\":false");
        payload.ShouldNotContain("\"email_verified\":\"");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S7")]
    public void Issue_GoogleCreatedUser_IsVerified()
    {
        var user = Anna();
        user.EmailConfirmed = true;
        user.GoogleEmailAuthoritative = true;

        new JsonWebToken(Issue(user, RoleNames.User).Value).GetPayloadValue<bool>("email_verified").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S7")]
    public void Issue_OtherClaims_AreUnchangedByTheVerifiedClaim()
    {
        var jwt = new JsonWebToken(Issue(Anna(), RoleNames.User).Value);

        jwt.Subject.ShouldBe(TestPrincipals.AnnaId.ToString("D"));
        jwt.GetPayloadValue<string>("email").ShouldBe("anna.k@example.com");
        jwt.Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value).ShouldBe(["User"]);
        jwt.Id.ShouldNotBeNullOrEmpty();
        jwt.Issuer.ShouldBe(TestSigningKeys.Issuer);
    }
}
