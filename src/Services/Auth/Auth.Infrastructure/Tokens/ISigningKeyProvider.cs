using Microsoft.IdentityModel.Tokens;

namespace Auth.Infrastructure.Tokens;

/// <summary>
/// Supplies the key material for access tokens (ADR-0005). Today the key comes from configuration; a Key Vault
/// based implementation can replace it without touching the callers.
/// </summary>
public interface ISigningKeyProvider
{
    /// <summary>The RFC 7638 thumbprint of the active public key (the <c>kid</c> of issued tokens).</summary>
    string KeyId { get; }

    /// <summary>RS256 credentials of the active key, used to sign access tokens.</summary>
    SigningCredentials SigningCredentials { get; }

    /// <summary>Every key a token may be verified with: the active key and the additional rotation keys.</summary>
    IReadOnlyList<SecurityKey> ValidationKeys { get; }

    /// <summary>The public parts of every key that is published in the JWKS document.</summary>
    IReadOnlyList<PublicSigningKey> PublishedKeys { get; }
}

/// <summary>The public part of a signing key, in the form published as a JSON Web Key.</summary>
/// <param name="KeyId">The RFC 7638 thumbprint.</param>
/// <param name="Modulus">RSA modulus, base64url.</param>
/// <param name="Exponent">RSA public exponent, base64url.</param>
public sealed record PublicSigningKey(string KeyId, string Modulus, string Exponent);
