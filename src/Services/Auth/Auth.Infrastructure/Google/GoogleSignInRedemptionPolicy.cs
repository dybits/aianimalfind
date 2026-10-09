using System.Security.Cryptography;
using System.Text;

namespace Auth.Infrastructure.Google;

/// <summary>The pure rules of the replay ledger: what is stored as the key and how long it must be kept.</summary>
public static class GoogleSignInRedemptionPolicy
{
    /// <summary>The size of the stored key: a SHA-256 hash.</summary>
    public const int NonceHashLength = 32;

    /// <summary>
    /// SHA-256 of the nonce verifier, over its ASCII (UTF-8) bytes. The same hash, base64url encoded, is the <c>nonce</c> the
    /// client puts into the Google sign-in request (PKCE-style S256), and the raw hash is the ledger key: the verifier itself
    /// is never stored.
    /// </summary>
    public static byte[] HashVerifier(string nonceVerifier)
    {
        ArgumentNullException.ThrowIfNull(nonceVerifier);

        return SHA256.HashData(Encoding.UTF8.GetBytes(nonceVerifier));
    }

    /// <summary>
    /// Until when a redeemed proof must stay in the ledger: as long as the token could still pass validation, that is
    /// <c>min(exp, iat + maxTokenAge) + clockSkew</c>. After this moment a replay is rejected by the token's age anyway, so
    /// the row can be deleted.
    /// </summary>
    public static DateTimeOffset ExpiresAt(DateTimeOffset tokenExpires, DateTimeOffset tokenIssuedAt, TimeSpan maxTokenAge, TimeSpan clockSkew)
    {
        var byAge = tokenIssuedAt + maxTokenAge;
        return (tokenExpires < byAge ? tokenExpires : byAge) + clockSkew;
    }
}
