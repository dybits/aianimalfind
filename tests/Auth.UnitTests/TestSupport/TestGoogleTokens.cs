using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Auth.UnitTests.TestSupport;

/// <summary>
/// Builds and signs fake Google ID tokens in memory. "Google" is a throw-away RSA-2048 key generated when the test run
/// starts; the "attacker" is a second key that uses the same <c>kid</c>, so a forged token names a key id Google does
/// publish. Nothing is read from a file and nothing is sent anywhere: no Google, no network.
/// </summary>
internal static class TestGoogleTokens
{
    public const string ClientId = "000000000000-fakeclientidfortests.apps.googleusercontent.com";
    public const string OtherClientId = "111111111111-anotherappnotours.apps.googleusercontent.com";
    public const string KeyId = "test-google-key-1";
    public const string Subject = "113456789012345678901";
    public const string Email = "anna.k@gmail.com";

    /// <summary>A nonce verifier as the client would send it (43 base64url characters). Not a secret: a test constant.</summary>
    public const string Verifier = "dGVzdC12ZXJpZmllci0xMjM0NTY3ODkwYWJjZGVmZ2g";

    private static readonly RSA _googleRsa = RSA.Create(2048);
    private static readonly RSA _attackerRsa = RSA.Create(2048);

    /// <summary>The key Google "publishes".</summary>
    public static RsaSecurityKey GoogleKey { get; } = new(_googleRsa.ExportParameters(includePrivateParameters: false)) { KeyId = KeyId };

    /// <summary>Another public key with a different identity, to simulate a rotated Google key.</summary>
    public static RsaSecurityKey RotatedGoogleKey { get; } = new(RSA.Create(2048).ExportParameters(includePrivateParameters: false)) { KeyId = "test-google-key-2" };

    /// <summary>The private half of the key Google "publishes" (signs the valid tokens).</summary>
    internal static RsaSecurityKey GoogleSigningKey { get; } = new(_googleRsa) { KeyId = KeyId };

    internal static RsaSecurityKey AttackerSigningKey { get; } = new(_attackerRsa) { KeyId = KeyId };

    public static string Base64Url(ReadOnlySpan<byte> bytes) => System.Buffers.Text.Base64Url.EncodeToString(bytes);

    /// <summary>BASE64URL(SHA-256(verifier)): the nonce a client sends to Google.</summary>
    public static string NonceFor(string verifier) => Base64Url(SHA256.HashData(Encoding.UTF8.GetBytes(verifier)));

    public static GoogleTokenBuilder Valid(DateTimeOffset now) => new(now);

    /// <summary>
    /// Replaces the email in the payload with another address and keeps header and signature: a claim edited after Google
    /// signed the token, so the signature no longer matches.
    /// </summary>
    public static string TamperPayload(string token)
    {
        var parts = token.Split('.');
        var json = Encoding.UTF8.GetString(System.Buffers.Text.Base64Url.DecodeFromChars(parts[1]));
        parts[1] = Base64Url(Encoding.UTF8.GetBytes(json.Replace(Email, "victim@gmail.com", StringComparison.Ordinal)));
        return string.Join('.', parts);
    }

    /// <summary>Flips one character in the signature part.</summary>
    public static string TamperSignature(string token) => FlipCharacter(token, partIndex: 2);

    private static string FlipCharacter(string token, int partIndex)
    {
        var parts = token.Split('.');
        var part = parts[partIndex].ToCharArray();
        var index = part.Length / 2;
        part[index] = part[index] == 'A' ? 'B' : 'A';
        parts[partIndex] = new string(part);
        return string.Join('.', parts);
    }
}

/// <summary>How a test token is signed.</summary>
internal enum GoogleTokenSigning
{
    Google,
    Attacker,
    AlgNone,
    Hs256WithThePublicKeyAsSecret,
}

/// <summary>Builds one fake ID token; every defect of the validator's test matrix is one switch.</summary>
internal sealed class GoogleTokenBuilder(DateTimeOffset now)
{
    private readonly Dictionary<string, object?> _claims = new()
    {
        ["iss"] = "https://accounts.google.com",
        ["aud"] = TestGoogleTokens.ClientId,
        ["sub"] = TestGoogleTokens.Subject,
        ["email"] = TestGoogleTokens.Email,
        ["email_verified"] = true,
        ["nonce"] = TestGoogleTokens.NonceFor(TestGoogleTokens.Verifier),
        ["iat"] = now.ToUnixTimeSeconds(),
        ["exp"] = now.AddHours(1).ToUnixTimeSeconds(),
        ["azp"] = TestGoogleTokens.ClientId,

        // Profile claims that Google Identity Services always includes; the validator must ignore them.
        ["name"] = "Anna Kowalska",
        ["picture"] = "https://example.invalid/avatar.png",
        ["given_name"] = "Anna",
        ["locale"] = "pl",
    };

    private GoogleTokenSigning _signing = GoogleTokenSigning.Google;
    private string _algorithm = SecurityAlgorithms.RsaSha256;
    private bool _withKeyId = true;

    public GoogleTokenBuilder With(string claim, object? value)
    {
        _claims[claim] = value;
        return this;
    }

    public GoogleTokenBuilder Without(string claim)
    {
        _claims.Remove(claim);
        return this;
    }

    public GoogleTokenBuilder WithIssuer(string issuer) => With("iss", issuer);

    public GoogleTokenBuilder WithAudience(string audience) => With("aud", audience);

    public GoogleTokenBuilder WithSubject(string subject) => With("sub", subject);

    public GoogleTokenBuilder WithEmail(string email) => With("email", email);

    public GoogleTokenBuilder WithEmailVerified(object? value) => With("email_verified", value);

    public GoogleTokenBuilder WithNonceFor(string verifier) => With("nonce", TestGoogleTokens.NonceFor(verifier));

    public GoogleTokenBuilder WithHd(string hostedDomain) => With("hd", hostedDomain);

    public GoogleTokenBuilder IssuedAt(DateTimeOffset issuedAt) => With("iat", issuedAt.ToUnixTimeSeconds());

    public GoogleTokenBuilder ExpiresAt(DateTimeOffset expires) => With("exp", expires.ToUnixTimeSeconds());

    public GoogleTokenBuilder SignedWithTheAttackersKey()
    {
        _signing = GoogleTokenSigning.Attacker;
        return this;
    }

    public GoogleTokenBuilder WithAlgNone()
    {
        _signing = GoogleTokenSigning.AlgNone;
        return this;
    }

    public GoogleTokenBuilder WithHs256UsingThePublicKey()
    {
        _signing = GoogleTokenSigning.Hs256WithThePublicKeyAsSecret;
        return this;
    }

    /// <summary>Signs with the Google key but with another RSA algorithm (RS384, PS256): the validator accepts RS256 only.</summary>
    public GoogleTokenBuilder WithAlgorithm(string algorithm)
    {
        _algorithm = algorithm;
        return this;
    }

    public GoogleTokenBuilder WithoutKeyId()
    {
        _withKeyId = false;
        return this;
    }

    public string Build()
    {
        var payload = JsonSerializer.Serialize(_claims.Where(pair => pair.Value is not null).ToDictionary(pair => pair.Key, pair => pair.Value));
        var handler = new JsonWebTokenHandler();

        switch (_signing)
        {
            case GoogleTokenSigning.AlgNone:
                var header = JsonSerializer.Serialize(_withKeyId
                    ? new Dictionary<string, string> { ["alg"] = "none", ["typ"] = "JWT", ["kid"] = TestGoogleTokens.KeyId }
                    : new Dictionary<string, string> { ["alg"] = "none", ["typ"] = "JWT" });
                return $"{TestGoogleTokens.Base64Url(Encoding.UTF8.GetBytes(header))}.{TestGoogleTokens.Base64Url(Encoding.UTF8.GetBytes(payload))}.";

            case GoogleTokenSigning.Hs256WithThePublicKeyAsSecret:
                // The classic algorithm-confusion attack: HS256 with the published public key as the HMAC secret.
                var publicKeyBytes = ExportPublicKey(TestGoogleTokens.GoogleKey);
                var hmacKey = new SymmetricSecurityKey(publicKeyBytes) { KeyId = _withKeyId ? TestGoogleTokens.KeyId : null };
                return handler.CreateToken(payload, new SigningCredentials(hmacKey, SecurityAlgorithms.HmacSha256), AdditionalHeader());

            default:
                var key = _signing == GoogleTokenSigning.Attacker ? TestGoogleTokens.AttackerSigningKey : TestGoogleTokens.GoogleSigningKey;
                return handler.CreateToken(
                    payload,
                    new SigningCredentials(new RsaSecurityKey(key.Rsa) { KeyId = _withKeyId ? key.KeyId : null }, _algorithm),
                    AdditionalHeader());
        }
    }

    private static Dictionary<string, object> AdditionalHeader() => new() { ["typ"] = "JWT" };

    private static byte[] ExportPublicKey(RsaSecurityKey key)
    {
        using var rsa = RSA.Create();
        rsa.ImportParameters(key.Parameters);
        return rsa.ExportSubjectPublicKeyInfo();
    }
}
