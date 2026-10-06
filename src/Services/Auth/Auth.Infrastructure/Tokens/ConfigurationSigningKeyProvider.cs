using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Auth.Infrastructure.Tokens;

/// <summary>
/// Reads the RSA signing key from configuration (<c>Jwt:SigningKey:PrivateKeyPem</c>; the value comes from Azure Key Vault) and the
/// optional public keys of a rotation (<c>Jwt:AdditionalPublicKeysPem</c>). The key id is the RFC 7638 thumbprint.
/// </summary>
public sealed class ConfigurationSigningKeyProvider : ISigningKeyProvider, IDisposable
{
    private readonly List<RSA> _keys = [];

    /// <summary>Imports the keys. Throws an exception that names the configuration key (never its value) when a key is invalid.</summary>
    public ConfigurationSigningKeyProvider(IOptions<JwtOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var jwt = options.Value;

        var pem = jwt.SigningKey.PrivateKeyPem;
        if (string.IsNullOrWhiteSpace(pem))
        {
            throw new InvalidOperationException($"Missing required configuration '{JwtOptions.PrivateKeyPemKey}'.");
        }

        var active = SigningKeyPem.TryImportPrivateKey(pem, out var problem)
            ?? throw new InvalidOperationException($"Configuration '{JwtOptions.PrivateKeyPemKey}' {problem}.");
        _keys.Add(active);

        var activeKey = CreateKey(active, ComputeKeyId(active));
        KeyId = activeKey.KeyId;
        SigningCredentials = new SigningCredentials(activeKey, SecurityAlgorithms.RsaSha256);

        var validationKeys = new List<SecurityKey> { activeKey };
        var published = new List<PublicSigningKey> { ToPublicKey(active, KeyId) };

        foreach (var additionalPem in jwt.AdditionalPublicKeysPem)
        {
            var additional = SigningKeyPem.TryImportPublicKey(additionalPem)
                ?? throw new InvalidOperationException($"Configuration '{JwtOptions.AdditionalPublicKeysKey}' contains an invalid RSA public key.");
            _keys.Add(additional);

            var keyId = ComputeKeyId(additional);
            if (validationKeys.Any(existing => existing.KeyId == keyId))
            {
                continue;
            }

            validationKeys.Add(CreateKey(additional, keyId));
            published.Add(ToPublicKey(additional, keyId));
        }

        ValidationKeys = validationKeys;
        PublishedKeys = published;
    }

    public string KeyId { get; }

    public SigningCredentials SigningCredentials { get; }

    public IReadOnlyList<SecurityKey> ValidationKeys { get; }

    public IReadOnlyList<PublicSigningKey> PublishedKeys { get; }

    public void Dispose()
    {
        foreach (var key in _keys)
        {
            key.Dispose();
        }
    }

    private static RsaSecurityKey CreateKey(RSA rsa, string keyId) => new(rsa)
    {
        KeyId = keyId,

        // The shared signature-provider cache is keyed by key id, so a provider of another instance (for example in
        // tests, or after a restart-less reload) could keep using an RSA object that has been disposed. This key owns
        // its providers instead.
        CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false },
    };

    private static PublicSigningKey ToPublicKey(RSA rsa, string keyId)
    {
        var parameters = rsa.ExportParameters(includePrivateParameters: false);
        return new PublicSigningKey(keyId, Base64UrlEncoder.Encode(parameters.Modulus), Base64UrlEncoder.Encode(parameters.Exponent));
    }

    private static string ComputeKeyId(RSA rsa)
    {
        var parameters = rsa.ExportParameters(includePrivateParameters: false);
        var jwk = new JsonWebKey
        {
            Kty = JsonWebAlgorithmsKeyTypes.RSA,
            N = Base64UrlEncoder.Encode(parameters.Modulus),
            E = Base64UrlEncoder.Encode(parameters.Exponent),
        };

        return Base64UrlEncoder.Encode(jwk.ComputeJwkThumbprint());
    }
}
