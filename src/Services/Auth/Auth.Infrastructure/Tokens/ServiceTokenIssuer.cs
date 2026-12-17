using System.Globalization;
using System.Security.Claims;
using Auth.Infrastructure.Erasure;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Auth.Infrastructure.Tokens;

/// <summary>
/// Signs the erasure service token with the same RS256 key and <c>kid</c> as the access tokens (so Main verifies it with the JWKS keys
/// it already loads). Claims: <c>iss</c>, a single <c>aud</c> (the internal audience, never <c>Jwt:Audience</c>), <c>sub</c>
/// (the configured caller), <c>scope=users.erase</c>, <c>erase_user</c> (the target of this call only), a unique <c>jti</c>,
/// <c>iat</c>, <c>nbf</c>, <c>exp</c> (60 s). Never <c>email</c> or <c>role</c>. The only input is the erase target.
/// </summary>
public sealed class ServiceTokenIssuer(
    IOptions<JwtOptions> jwtOptions,
    IOptions<ErasureOptions> erasureOptions,
    ISigningKeyProvider keys,
    TimeProvider timeProvider) : IServiceTokenIssuer
{
    /// <summary>The scope that allows the erase call.</summary>
    public const string ErasureScope = "users.erase";

    /// <summary>The claim that binds the token to one user (the route user of the call).</summary>
    public const string EraseUserClaim = "erase_user";

    private readonly JsonWebTokenHandler _handler = new();

    /// <summary>The scope that allows the read-only removal check of FEAT-040. It cannot erase.</summary>
    public const string RemovalCheckScope = "users.removal-check";

    public string IssueErasureToken(Guid erasedUserId)
    {
        if (erasedUserId == Guid.Empty)
        {
            throw new ArgumentException("The user to erase must not be empty.", nameof(erasedUserId));
        }

        return Issue(erasedUserId, ErasureScope);
    }

    public string IssueRemovalCheckToken(Guid userId)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("The user to check must not be empty.", nameof(userId));
        }

        return Issue(userId, RemovalCheckScope);
    }

    private string Issue(Guid userId, string scope)
    {
        var erasure = erasureOptions.Value;
        var now = timeProvider.GetUtcNow();

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, erasure.ServiceTokenSubject!),
            new("scope", scope),
            new(EraseUserClaim, userId.ToString("D", CultureInfo.InvariantCulture)),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)),
        };

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = jwtOptions.Value.Issuer,
            Audience = erasure.ServiceTokenAudience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = (now + erasure.ServiceTokenLifetime).UtcDateTime,
            SigningCredentials = keys.SigningCredentials,
            TokenType = AccessTokenIssuer.TokenType,
        };

        return _handler.CreateToken(descriptor);
    }
}
