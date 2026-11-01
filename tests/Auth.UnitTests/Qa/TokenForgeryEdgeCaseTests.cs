using System.Security.Claims;
using System.Security.Cryptography;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Auth.UnitTests.Qa;

/// <summary>
/// QA iteration 1 (PR B): forged and malformed access tokens that the existing token tests do not build. Every case
/// is validated with the same parameters the JwtBearer middleware uses (<see cref="JwtValidationParametersFactory"/>).
/// </summary>
public sealed class TokenForgeryEdgeCaseTests : IDisposable
{
    private readonly ConfigurationSigningKeyProvider _keys = TestSigningKeys.Provider();
    private readonly JwtOptions _options = TestSigningKeys.Options();
    private readonly JsonWebTokenHandler _handler = new();

    public void Dispose() => _keys.Dispose();

    private Task<TokenValidationResult> ValidateAsync(string token) =>
        _handler.ValidateTokenAsync(token, JwtValidationParametersFactory.Create(_options, _keys));

    /// <summary>
    /// Signs a token whose claims are correct (issuer, audience, 15 minutes) with a chosen key, algorithm, <c>kid</c>
    /// and extra header members.
    /// </summary>
    private static string Forge(
        string privatePem,
        string algorithm = SecurityAlgorithms.RsaSha256,
        string? keyId = null,
        IDictionary<string, object>? extraHeaders = null,
        bool withExpiry = true)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(privatePem);
        var key = new RsaSecurityKey(rsa.ExportParameters(true)) { KeyId = keyId };
        var now = DateTime.UtcNow;
        if (!withExpiry)
        {
            // JsonWebTokenHandler adds a default expiry to a descriptor without one, so the payload is written by hand.
            var iat = new DateTimeOffset(now).ToUnixTimeSeconds();
            var payload = $"{{\"sub\":\"{TestPrincipals.AnnaId:D}\",\"iss\":\"{TestSigningKeys.Issuer}\",\"aud\":\"aianimalfind-api\",\"iat\":{iat},\"nbf\":{iat}}}";
            var headers = new Dictionary<string, object> { ["typ"] = AccessTokenIssuer.TokenType };
            return new JsonWebTokenHandler().CreateToken(payload, new SigningCredentials(key, algorithm), headers);
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity([new Claim("sub", TestPrincipals.AnnaId.ToString("D")), new Claim("role", "Admin")]),
            Issuer = TestSigningKeys.Issuer,
            Audience = "aianimalfind-api",
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(15),
            SigningCredentials = new SigningCredentials(key, algorithm),
            TokenType = AccessTokenIssuer.TokenType,
            AdditionalHeaderClaims = extraHeaders,
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    [Trait("AC", "US-12/S3")]
    public async Task Validate_ForeignKeyThatClaimsTheKidOfTheRealKey_IsRejected()
    {
        // kid confusion: the attacker copies the published kid but signs with his own key.
        var token = Forge(TestSigningKeys.ForeignPrivatePem, keyId: _keys.KeyId);

        (await ValidateAsync(token)).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    [Trait("AC", "US-12/S3")]
    public async Task Validate_ForeignKeyWithAnUnknownKid_IsRejected()
    {
        var token = Forge(TestSigningKeys.ForeignPrivatePem, keyId: "not-a-published-kid");

        (await ValidateAsync(token)).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    [Trait("AC", "US-12/S3")]
    public async Task Validate_ForeignKeyWithoutAKid_IsRejected()
    {
        var token = Forge(TestSigningKeys.ForeignPrivatePem, keyId: null);

        (await ValidateAsync(token)).IsValid.ShouldBeFalse();
    }

    [Theory]
    [InlineData(SecurityAlgorithms.RsaSha384)]
    [InlineData(SecurityAlgorithms.RsaSha512)]
    [Trait("AC", "US-5/S5")]
    public async Task Validate_RealKeyButAnotherSignatureAlgorithm_IsRejected(string algorithm)
    {
        // Only RS256 is allowed, even when the signature is made with the genuine private key.
        var token = Forge(TestSigningKeys.ActivePrivatePem, algorithm, _keys.KeyId);

        (await ValidateAsync(token)).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public async Task Validate_GenuineKeyWithAllClaimsCorrect_IsAcceptedSoTheForgeHelperIsTrustworthy()
    {
        var token = Forge(TestSigningKeys.ActivePrivatePem, keyId: _keys.KeyId);

        (await ValidateAsync(token)).IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public async Task Validate_TokenWithoutExpiry_IsRejected()
    {
        var token = Forge(TestSigningKeys.ActivePrivatePem, keyId: _keys.KeyId, withExpiry: false);

        var result = await ValidateAsync(token);

        result.IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public async Task Validate_AttackerKeyEmbeddedInTheJwkHeader_IsNotTrusted()
    {
        using var attacker = RSA.Create(2048);
        var embedded = JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(attacker.ExportParameters(false)));
        var headers = new Dictionary<string, object>
        {
            ["jwk"] = new Dictionary<string, object> { ["kty"] = "RSA", ["n"] = embedded.N, ["e"] = embedded.E },
        };
        var token = Forge(attacker.ExportPkcs8PrivateKeyPem(), keyId: _keys.KeyId, extraHeaders: headers);

        (await ValidateAsync(token)).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public async Task Validate_JkuHeaderPointingToTheAttacker_IsNotFollowed()
    {
        var headers = new Dictionary<string, object> { ["jku"] = "https://evil.example/jwks.json" };
        var token = Forge(TestSigningKeys.ForeignPrivatePem, keyId: _keys.KeyId, extraHeaders: headers);

        (await ValidateAsync(token)).IsValid.ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a")]
    [InlineData("a.b")]
    [InlineData("a.b.c")]
    [InlineData("....")]
    [InlineData("eyJ" + "hbGciOiJSUzI1NiJ9..")]
    [Trait("AC", "US-5/S5")]
    [Trait("AC", "US-7/S3")]
    public async Task Validate_MalformedTokenText_IsRejectedWithoutThrowing(string token)
    {
        var result = await ValidateAsync(token);

        result.IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public async Task Validate_TokenIssuedByTheRealIssuerForAnotherAudienceAndType_IsRejectedForBoth()
    {
        // An ID-token-like JWT (typ=JWT) for another audience must not be usable as an access token.
        var token = TestTokenFactory.Create(TestSigningKeys.ActivePrivatePem, audience: "other-api", type: "JWT");

        (await ValidateAsync(token)).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-5/S1")]
    public async Task Issue_UserWithPasswordHashAndSecurityStamp_PayloadHasOnlyTheDocumentedClaims()
    {
        var issuer = new AccessTokenIssuer(Options.Create(_options), _keys, new FakeTimeProvider(DateTimeOffset.UtcNow));
        var user = new AppUser { Id = TestPrincipals.AnnaId, Email = "anna.k@example.com", PasswordHash = "SECRET-HASH", SecurityStamp = "SECRET-STAMP" };

        var token = issuer.Issue(user, [RoleNames.User]).Value;

        var payload = Base64UrlEncoder.Decode(token.Split('.')[1]);
        payload.ShouldNotContain("SECRET-HASH");
        payload.ShouldNotContain("SECRET-STAMP");
        var result = await ValidateAsync(token);
        result.IsValid.ShouldBeTrue();
        result.Claims.Keys.Order().ShouldBe(["aud", "email", "email_verified", "exp", "iat", "iss", "jti", "nbf", "role", "sub"]);
    }
}
