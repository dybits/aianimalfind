using System.Buffers.Text;
using System.Security.Cryptography;

namespace Auth.Infrastructure.Tokens;

/// <summary>
/// Hashes refresh tokens for storage: base64url-decode the 32-byte value, then SHA-256. Anything that is not a
/// well-formed token is rejected without a database call and without an exception.
/// </summary>
public static class RefreshTokenHasher
{
    /// <summary>Number of random bytes in a token (256 bit).</summary>
    public const int TokenBytes = 32;

    /// <summary>Length of the base64url text of a token.</summary>
    public const int TokenLength = 43;

    /// <summary>Hashes a well-formed token; returns <see langword="false"/> for null, empty or malformed input.</summary>
    public static bool TryHash(string? token, out byte[] hash)
    {
        hash = [];
        if (token is null || token.Length != TokenLength || !token.All(IsBase64UrlCharacter))
        {
            return false;
        }

        Span<byte> raw = stackalloc byte[TokenBytes];
        if (!TryDecode(token, raw))
        {
            return false;
        }

        hash = SHA256.HashData(raw);
        return true;
    }

    /// <summary>Hashes a token the server generated itself; throws if it is not well-formed (an empty hash must never be stored).</summary>
    public static byte[] HashToken(string token) =>
        TryHash(token, out var hash) ? hash : throw new ArgumentException("The value is not a well-formed refresh token.", nameof(token));

    /// <summary>Hashes the raw token bytes.</summary>
    public static byte[] Hash(ReadOnlySpan<byte> rawToken) => SHA256.HashData(rawToken);

    private static bool IsBase64UrlCharacter(char character) =>
        char.IsAsciiLetterOrDigit(character) || character is '-' or '_';

    private static bool TryDecode(string token, Span<byte> destination)
    {
        // TryDecodeFromChars reports invalid input (for example non-zero padding bits) by throwing, not by returning
        // false; a client-supplied string must never cause an exception.
        try
        {
            return Base64Url.TryDecodeFromChars(token, destination, out var written) && written == destination.Length;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
