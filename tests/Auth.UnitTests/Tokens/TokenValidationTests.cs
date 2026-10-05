using System.Text.Json;
using Auth.Api.Features.Jwks;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Auth.UnitTests.Tokens;

/// <summary>Validates tokens with the same rules the JwtBearer middleware uses (<see cref="JwtValidationParametersFactory"/>).</summary>
public sealed class TokenValidationTests : IDisposable
{
    private readonly ConfigurationSigningKeyProvider _keys = TestSigningKeys.Provider();
    private readonly JwtOptions _options = TestSigningKeys.Options();
    private readonly JsonWebTokenHandler _handler = new();

    public void Dispose() => _keys.Dispose();

    private TokenValidationParameters Parameters() => JwtValidationParametersFactory.Create(_options, _keys);

    private string IssueAt(DateTimeOffset now)
    {
        var issuer = new AccessTokenIssuer(Options.Create(_options), _keys, new FakeTimeProvider(now));
        var user = new AppUser { Id = TestPrincipals.AnnaId, Email = "anna.k@example.com" };
        return issuer.Issue(user, [RoleNames.User]).Value;
    }

    private async Task<TokenValidationResult> ValidateAsync(string token, TokenValidationParameters? parameters = null) =>
        await _handler.ValidateTokenAsync(token, parameters ?? Parameters());

    [Fact]
    [Trait("AC", "US-5/S5")]
    public async Task Validate_FreshToken_IsValidAndExposesSubjectAndRole()
    {
        var result = await ValidateAsync(IssueAt(DateTimeOffset.UtcNow));

        result.IsValid.ShouldBeTrue();
        result.ClaimsIdentity.FindFirst("sub")!.Value.ShouldBe(TestPrincipals.AnnaId.ToString("D"));
        result.ClaimsIdentity.IsAuthenticated.ShouldBeTrue();
        new System.Security.Claims.ClaimsPrincipal(result.ClaimsIdentity).IsInRole(RoleNames.User).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    [Trait("AC", "US-7/S3")]
    public async Task Validate_ExpiredBeyondClockSkew_IsRejected()
    {
        var result = await ValidateAsync(IssueAt(DateTimeOffset.UtcNow - TimeSpan.FromMinutes(17)));

        result.IsValid.ShouldBeFalse();
        result.Exception.ShouldBeOfType<SecurityTokenExpiredException>();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public async Task Validate_ExpiredWithinClockSkew_IsStillAccepted()
    {
        var result = await ValidateAsync(IssueAt(DateTimeOffset.UtcNow - TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(30)));

        result.IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public async Task Validate_NotYetValid_IsRejected()
    {
        var result = await ValidateAsync(IssueAt(DateTimeOffset.UtcNow + TimeSpan.FromMinutes(10)));

        result.IsValid.ShouldBeFalse();
        result.Exception.ShouldBeOfType<SecurityTokenNotYetValidException>();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    [Trait("AC", "US-7/S3")]
    public async Task Validate_PayloadAltered_IsRejected()
    {
        var token = IssueAt(DateTimeOffset.UtcNow);
        var parts = token.Split('.');
        var payload = Base64UrlEncoder.Decode(parts[1]).Replace("\"User\"", "\"Admin\"", StringComparison.Ordinal);
        var tampered = $"{parts[0]}.{Base64UrlEncoder.Encode(payload)}.{parts[2]}";

        var result = await ValidateAsync(tampered);

        result.IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    [Trait("AC", "US-7/S3")]
    public async Task Validate_SignedWithAnotherKey_IsRejected()
    {
        var token = TestTokenFactory.Create(TestSigningKeys.ForeignPrivatePem);

        var result = await ValidateAsync(token);

        result.IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public async Task Validate_AlgorithmNone_IsRejected()
    {
        var result = await ValidateAsync(TestTokenFactory.CreateUnsigned());

        result.IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public async Task Validate_Hs256SignedWithThePublicKey_IsRejected()
    {
        var token = TestTokenFactory.CreateHmacSignedWithPublicKey(TestSigningKeys.PublicPemOf(TestSigningKeys.ActivePrivatePem));

        var result = await ValidateAsync(token);

        result.IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public async Task Validate_WrongTokenType_IsRejected()
    {
        var token = TestTokenFactory.Create(TestSigningKeys.ActivePrivatePem, type: "JWT");

        var result = await ValidateAsync(token);

        result.IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public async Task Validate_WrongIssuer_IsRejected()
    {
        var token = TestTokenFactory.Create(TestSigningKeys.ActivePrivatePem, issuer: "https://evil.example");

        (await ValidateAsync(token)).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public async Task Validate_WrongAudience_IsRejected()
    {
        var token = TestTokenFactory.Create(TestSigningKeys.ActivePrivatePem, audience: "another-api");

        (await ValidateAsync(token)).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public async Task Validate_SameKeyCorrectClaims_IsValid()
    {
        var token = TestTokenFactory.Create(TestSigningKeys.ActivePrivatePem);

        (await ValidateAsync(token)).IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-12/S1")]
    public async Task Validate_AgainstThePublishedJwks_IssuedTokenIsValid()
    {
        var token = IssueAt(DateTimeOffset.UtcNow);
        var jwksJson = JsonSerializer.Serialize(new JwksHandler(_keys).Handle().Value, JsonSerializerOptions.Web);
        var keySet = new JsonWebKeySet(jwksJson);
        var parameters = Parameters();
        parameters.IssuerSigningKeys = keySet.GetSigningKeys();

        var result = await ValidateAsync(token, parameters);

        result.IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-12/S3")]
    public async Task Validate_ForeignIssuerTokenAgainstThePublishedJwks_IsRejected()
    {
        var token = TestTokenFactory.Create(TestSigningKeys.ForeignPrivatePem);
        var jwksJson = JsonSerializer.Serialize(new JwksHandler(_keys).Handle().Value, JsonSerializerOptions.Web);
        var parameters = Parameters();
        parameters.IssuerSigningKeys = new JsonWebKeySet(jwksJson).GetSigningKeys();

        var result = await ValidateAsync(token, parameters);

        result.IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-12/S1")]
    public async Task Validate_TokenSignedByARotatedOutKeyThatIsStillPublished_IsValid()
    {
        var oldToken = TestTokenFactory.Create(TestSigningKeys.RotationPrivatePem);
        using var rotated = TestSigningKeys.Provider(
            TestSigningKeys.ActivePrivatePem,
            TestSigningKeys.PublicPemOf(TestSigningKeys.RotationPrivatePem));
        var parameters = JwtValidationParametersFactory.Create(_options, rotated);

        var result = await ValidateAsync(oldToken, parameters);

        result.IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public void Create_Parameters_RequireTheDocumentedRules()
    {
        var parameters = Parameters();

        parameters.ValidAlgorithms.ShouldBe([SecurityAlgorithms.RsaSha256]);
        parameters.ValidTypes.ShouldBe(["at+jwt"]);
        parameters.RequireSignedTokens.ShouldBeTrue();
        parameters.RequireExpirationTime.ShouldBeTrue();
        parameters.ValidateIssuer.ShouldBeTrue();
        parameters.ValidateAudience.ShouldBeTrue();
        parameters.ValidateLifetime.ShouldBeTrue();
        parameters.ValidateIssuerSigningKey.ShouldBeTrue();
        parameters.ClockSkew.ShouldBe(TimeSpan.FromMinutes(1));
    }
}
