using System.Buffers.Text;
using System.Security.Cryptography;

namespace Auth.Infrastructure.Tokens;

/// <summary>Creates the random value of a refresh token.</summary>
public interface IRefreshTokenGenerator
{
    /// <summary>A new token: 32 cryptographically random bytes as base64url (43 characters).</summary>
    string Generate();
}

/// <summary><see cref="IRefreshTokenGenerator"/> backed by <see cref="RandomNumberGenerator"/>.</summary>
public sealed class RandomRefreshTokenGenerator : IRefreshTokenGenerator
{
    public string Generate() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(RefreshTokenHasher.TokenBytes));
}
