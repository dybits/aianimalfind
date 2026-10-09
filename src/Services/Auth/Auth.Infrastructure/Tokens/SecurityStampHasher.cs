using System.Security.Cryptography;
using System.Text;

namespace Auth.Infrastructure.Tokens;

/// <summary>
/// The binding of a refresh session to the security stamp of its user (ADR-0010). A session stores
/// <c>SHA-256(UTF-8(SecurityStamp))</c> at creation; rotation compares it with the stamp the user has now. The stamp itself
/// is never stored a second time.
/// </summary>
public static class SecurityStampHasher
{
    /// <summary>The length of the stored hash in bytes.</summary>
    public const int HashLength = 32;

    /// <summary>The hash stored with a session. A missing stamp (never the case for a stored account) hashes like an empty one.</summary>
    public static byte[] Hash(string? securityStamp) => SHA256.HashData(Encoding.UTF8.GetBytes(securityStamp ?? string.Empty));

    /// <summary>
    /// True when the hash stored with a session belongs to the given stamp. Constant-time. Fails closed: a missing hash or one of
    /// the wrong length never matches, and the 32 zero bytes that migrated rows carry never match either, because no SHA-256 of a
    /// stamp equals them.
    /// </summary>
    public static bool Matches(byte[]? storedHash, string? currentSecurityStamp) =>
        storedHash is { Length: HashLength } && CryptographicOperations.FixedTimeEquals(storedHash, Hash(currentSecurityStamp));
}
