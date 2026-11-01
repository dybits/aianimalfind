using System.Buffers.Text;
using System.Security.Cryptography;
using Auth.Infrastructure.Tokens;

namespace Auth.Infrastructure.EmailVerification;

/// <summary>Generates 256-bit verification tokens from the operating system CSPRNG (ADR-0025).</summary>
public sealed class EmailVerificationTokenGenerator : IEmailVerificationTokenGenerator
{
    /// <inheritdoc/>
    public string Generate() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(RefreshTokenHasher.TokenBytes));
}
