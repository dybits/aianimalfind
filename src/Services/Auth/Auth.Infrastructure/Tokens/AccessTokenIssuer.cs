using System.Globalization;
using System.Security.Claims;
using Auth.Infrastructure.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Auth.Infrastructure.Tokens;

/// <summary>
/// Issues RS256 JWT access tokens (RFC 9068 profile): header <c>typ=at+jwt</c> and <c>kid</c>; claims <c>sub</c>,
/// <c>email</c>, <c>email_verified</c> (JSON boolean from <c>EmailConfirmed</c>, FEAT-013, ADR-0025), <c>role</c> (one per role), <c>jti</c>, <c>iat</c>, <c>nbf</c>, <c>exp</c>, <c>iss</c>, <c>aud</c>.
/// No password data, names or phone numbers are ever added.
/// </summary>
public sealed class AccessTokenIssuer(IOptions<JwtOptions> options, ISigningKeyProvider keys, TimeProvider timeProvider) : IAccessTokenIssuer
{
    /// <summary>The JWT <c>typ</c> header value of access tokens.</summary>
    public const string TokenType = "at+jwt";

    /// <summary>The claim type that carries a role (JWT short name, no inbound or outbound claim mapping).</summary>
    public const string ClaimTypeRole = "role";

    /// <summary>The claim that tells Main whether the account's address is verified: a JSON boolean on every access token. A missing claim means not verified.</summary>
    public const string ClaimTypeEmailVerified = "email_verified";

    private readonly JsonWebTokenHandler _handler = new();

    public AccessToken Issue(AppUser user, IReadOnlyCollection<string> roles)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(roles);

        var jwt = options.Value;
        var now = timeProvider.GetUtcNow();
        var expires = now + jwt.AccessTokenLifetime;

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString("D", CultureInfo.InvariantCulture)),
            new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
            new(ClaimTypeEmailVerified, user.EmailConfirmed ? "true" : "false", ClaimValueTypes.Boolean),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)),
        };
        claims.AddRange(roles.Select(role => new Claim(ClaimTypeRole, role)));

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = keys.SigningCredentials,
            TokenType = TokenType,
        };

        return new AccessToken(_handler.CreateToken(descriptor), (int)jwt.AccessTokenLifetime.TotalSeconds);
    }
}
