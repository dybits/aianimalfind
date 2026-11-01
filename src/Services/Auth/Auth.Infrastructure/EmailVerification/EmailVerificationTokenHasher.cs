using Auth.Infrastructure.Tokens;

namespace Auth.Infrastructure.EmailVerification;

/// <summary>
/// Hashes verification tokens for storage (SHA-256 of the 32 decoded bytes). A thin type over <see cref="RefreshTokenHasher"/> so the two
/// purposes stay separate; anything that is not a well-formed token is rejected without an exception.
/// </summary>
internal static class EmailVerificationTokenHasher
{
    /// <summary>Hashes a well-formed token; <see langword="false"/> for null, empty or malformed input.</summary>
    public static bool TryHash(string? token, out byte[] hash) => RefreshTokenHasher.TryHash(token, out hash);

    /// <summary>Hashes a token the server generated itself; throws if it is not well-formed.</summary>
    public static byte[] HashToken(string token) => RefreshTokenHasher.HashToken(token);
}
