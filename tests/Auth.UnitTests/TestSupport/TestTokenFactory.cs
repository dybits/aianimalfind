using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Auth.UnitTests.TestSupport;

/// <summary>Creates access tokens that deviate from what Auth issues, to prove that validation rejects them.</summary>
internal static class TestTokenFactory
{
    public static string Create(
        string privatePem,
        string issuer = TestSigningKeys.Issuer,
        string audience = "aianimalfind-api",
        string type = "at+jwt",
        DateTimeOffset? issuedAt = null,
        TimeSpan? lifetime = null)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(privatePem);
        var credentials = new SigningCredentials(new RsaSecurityKey(rsa.ExportParameters(true)), SecurityAlgorithms.RsaSha256);
        return Sign(credentials, issuer, audience, type, issuedAt, lifetime);
    }

    /// <summary>Signs with HS256 using the public key bytes as the secret (the classic algorithm-confusion attack).</summary>
    public static string CreateHmacSignedWithPublicKey(string publicPem, string issuer = TestSigningKeys.Issuer, string audience = "aianimalfind-api")
    {
        var secret = System.Text.Encoding.UTF8.GetBytes(publicPem);
        var credentials = new SigningCredentials(new SymmetricSecurityKey(secret), SecurityAlgorithms.HmacSha256);
        return Sign(credentials, issuer, audience, "at+jwt", null, null);
    }

    /// <summary>An unsigned token with <c>alg=none</c>.</summary>
    public static string CreateUnsigned(string issuer = TestSigningKeys.Issuer, string audience = "aianimalfind-api")
    {
        var header = Base64UrlEncoder.Encode("{\"alg\":\"none\",\"typ\":\"at+jwt\"}");
        var now = DateTimeOffset.UtcNow;
        var payload = Base64UrlEncoder.Encode(
            $"{{\"sub\":\"{Guid.NewGuid()}\",\"iss\":\"{issuer}\",\"aud\":\"{audience}\",\"exp\":{now.AddMinutes(10).ToUnixTimeSeconds()},\"nbf\":{now.AddMinutes(-1).ToUnixTimeSeconds()}}}");
        return $"{header}.{payload}.";
    }

    private static string Sign(SigningCredentials credentials, string issuer, string audience, string type, DateTimeOffset? issuedAt, TimeSpan? lifetime)
    {
        var now = issuedAt ?? DateTimeOffset.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString("D")), new Claim("role", "User")]),
            Issuer = issuer,
            Audience = audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = (now + (lifetime ?? TimeSpan.FromMinutes(15))).UtcDateTime,
            SigningCredentials = credentials,
            TokenType = type,
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
