using Auth.Api.Features.Jwks;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Auth.UnitTests.Tokens;

/// <summary>
/// FEAT-002 rotation: Auth now starts with a new signing key only (the old key was never published again). The live
/// proof against the real vault is the manual check M19; these tests show the rules at unit level.
/// </summary>
public sealed class KeyRotationTests : IDisposable
{
    // "Old" is the key that is retired; "new" is the key that was generated into the vault.
    private readonly ConfigurationSigningKeyProvider _oldKeys = TestSigningKeys.Provider(TestSigningKeys.ForeignPrivatePem);
    private readonly ConfigurationSigningKeyProvider _newKeys = TestSigningKeys.Provider(TestSigningKeys.ActivePrivatePem);
    private readonly JsonWebTokenHandler _handler = new();

    public void Dispose()
    {
        _oldKeys.Dispose();
        _newKeys.Dispose();
    }

    // Tokens are issued "now" (token validation itself uses the real clock, as the JwtBearer middleware does).
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);

    private string Issue(ConfigurationSigningKeyProvider keys, JwtOptions options)
    {
        var issuer = new AccessTokenIssuer(Options.Create(options), keys, _time);
        var user = new AppUser { Id = TestPrincipals.AnnaId, Email = "anna.k@example.com" };
        return issuer.Issue(user, [RoleNames.User]).Value;
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-2/S1")]
    public void NewKeyOnly_JwksListsExactlyOneKeyAndItIsTheKeyOfTheIssuedToken()
    {
        var options = TestSigningKeys.Options(TestSigningKeys.ActivePrivatePem);
        var token = new JsonWebToken(Issue(_newKeys, options));

        var jwks = new JwksHandler(_newKeys).Handle().Value.ShouldNotBeNull();

        var key = jwks.Keys.ShouldHaveSingleItem();
        key.Kid.ShouldBe(token.Kid);
        key.Kid.ShouldNotBe(_oldKeys.KeyId);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-2/S1")]
    public void NewKey_HasAnotherKeyIdThanTheOldKey()
    {
        _newKeys.KeyId.ShouldNotBe(_oldKeys.KeyId);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-2/S2")]
    public void OldKeyId_IsNotPublishedAfterTheRotation()
    {
        var jwks = new JwksHandler(_newKeys).Handle().Value.ShouldNotBeNull();

        jwks.Keys.ShouldNotContain(key => key.Kid == _oldKeys.KeyId);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-2/S2")]
    public async Task TokenOfTheOldKey_WithAFutureExpiry_IsRejectedBecauseOfTheKeyNotBecauseOfExpiry()
    {
        var oldOptions = TestSigningKeys.Options(TestSigningKeys.ForeignPrivatePem);
        var oldToken = Issue(_oldKeys, oldOptions);
        new JsonWebToken(oldToken).ValidTo.ShouldBeGreaterThan(_time.GetUtcNow().UtcDateTime, "the old token must still be inside its lifetime");

        var newOptions = TestSigningKeys.Options(TestSigningKeys.ActivePrivatePem);
        var result = await _handler.ValidateTokenAsync(oldToken, JwtValidationParametersFactory.Create(newOptions, _newKeys));

        result.IsValid.ShouldBeFalse();
        // Not SecurityTokenExpiredException: the token is rejected because its key is unknown, not because it is old.
        result.Exception.ShouldBeOfType<SecurityTokenSignatureKeyNotFoundException>();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-2/S2")]
    public async Task TokenOfTheNewKey_IsAccepted()
    {
        var newOptions = TestSigningKeys.Options(TestSigningKeys.ActivePrivatePem);
        var token = Issue(_newKeys, newOptions);

        var result = await _handler.ValidateTokenAsync(token, JwtValidationParametersFactory.Create(newOptions, _newKeys));

        result.IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-2/S2")]
    public void CommittedSettings_PublishNoAdditionalPublicKey()
    {
        foreach (var file in new[] { "appsettings.json", "appsettings.Development.json" })
        {
            var configuration = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile(file, optional: false)
                .Build();

            configuration.GetSection(JwtOptions.AdditionalPublicKeysKey).GetChildren().ShouldBeEmpty(file);
        }
    }
}
