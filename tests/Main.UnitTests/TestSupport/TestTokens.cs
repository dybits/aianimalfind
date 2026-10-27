using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Main.UnitTests.TestSupport;

/// <summary>
/// Access tokens signed with an in-memory RSA key, shaped like Auth's (RS256, <c>typ=at+jwt</c>, claims <c>sub</c>, <c>email</c>,
/// <c>role</c>). Nothing here is a real key or a real account.
/// </summary>
internal sealed class TestTokens : IDisposable
{
    public const string Issuer = "https://localhost:7101";
    public const string Audience = "aianimalfind-api";
    public const string KeyId = "test-key-1";

    private readonly RSA _rsa = RSA.Create(2048);

    public TestTokens()
    {
        SigningKey = new RsaSecurityKey(_rsa) { KeyId = KeyId };
    }

    public RsaSecurityKey SigningKey { get; }

    /// <summary>The public key as Auth publishes it, for the validation side.</summary>
    public RsaSecurityKey PublicKey => new(_rsa.ExportParameters(false)) { KeyId = KeyId };

    public string Create(
        Guid? subject = null,
        string? email = "anna@example.com",
        string[]? roles = null,
        string issuer = Issuer,
        string audience = Audience,
        string tokenType = "at+jwt",
        DateTime? notBefore = null,
        DateTime? expires = null,
        string? keyId = KeyId,
        bool signed = true,
        SecurityKey? signingKey = null,
        string algorithm = SecurityAlgorithms.RsaSha256)
    {
        var claims = new Dictionary<string, object> { ["sub"] = (subject ?? Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e")).ToString("D") };
        if (email is not null)
        {
            claims["email"] = email;
        }

        if (roles is { Length: > 0 })
        {
            claims["role"] = roles;
        }

        var now = DateTime.UtcNow;
        var key = signingKey ?? new RsaSecurityKey(_rsa) { KeyId = keyId };
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            TokenType = tokenType,
            Claims = claims,
            NotBefore = notBefore ?? now.AddMinutes(-1),
            Expires = expires ?? now.AddMinutes(14),
            SigningCredentials = signed ? new SigningCredentials(key, algorithm) : null,
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    public const string InternalAudience = "aianimalfind-main-internal";

    /// <summary>A service token shaped like the one Auth sends to Main (FEAT-010): <c>sub=service:auth</c>, <c>scope</c>, no email and no role.</summary>
    public string CreateServiceToken(
        string subject = "service:auth",
        string? scope = "users.erase",
        string audience = InternalAudience,
        string issuer = Issuer,
        string tokenType = "at+jwt",
        DateTime? expires = null)
    {
        var claims = new Dictionary<string, object> { ["sub"] = subject, ["jti"] = Guid.NewGuid().ToString("D") };
        if (scope is not null)
        {
            claims["scope"] = scope;
        }

        var now = DateTime.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            TokenType = tokenType,
            Claims = claims,
            NotBefore = now.AddSeconds(-5),
            Expires = expires ?? now.AddSeconds(60),
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(_rsa) { KeyId = KeyId }, SecurityAlgorithms.RsaSha256),
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    /// <summary>A symmetric key, for the "HS256 token" attack: it must never validate whatever the key set says.</summary>
    public static SymmetricSecurityKey SymmetricKey() => new(Encoding.UTF8.GetBytes(new string('k', 64))) { KeyId = KeyId };

    /// <summary>The JWKS document Auth would publish for <see cref="PublicKey"/> (and optionally a key without an id).</summary>
    public string JwksJson(bool includeKeyWithoutId = false)
    {
        var parameters = _rsa.ExportParameters(false);
        var key = $$"""{"kty":"RSA","use":"sig","alg":"RS256","kid":"{{KeyId}}","n":"{{Base64UrlEncoder.Encode(parameters.Modulus!)}}","e":"{{Base64UrlEncoder.Encode(parameters.Exponent!)}}"}""";
        var noId = $$"""{"kty":"RSA","use":"sig","alg":"RS256","n":"{{Base64UrlEncoder.Encode(parameters.Modulus!)}}","e":"{{Base64UrlEncoder.Encode(parameters.Exponent!)}}"}""";
        return includeKeyWithoutId ? $$"""{"keys":[{{key}},{{noId}}]}""" : $$"""{"keys":[{{key}}]}""";
    }

    public void Dispose() => _rsa.Dispose();
}
