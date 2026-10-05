using Microsoft.IdentityModel.Tokens;

namespace Auth.Infrastructure.Tokens;

/// <summary>
/// Builds the access-token validation rules. Used by the JwtBearer configuration and by tests, so both agree:
/// RS256 only, <c>typ=at+jwt</c>, issuer, audience, lifetime and signature are required.
/// </summary>
public static class JwtValidationParametersFactory
{
    /// <summary>Creates the validation parameters for the given settings and key set.</summary>
    public static TokenValidationParameters Create(JwtOptions options, ISigningKeyProvider keys)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(keys);

        return new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = options.Issuer,
            ValidateAudience = true,
            ValidAudience = options.Audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = keys.ValidationKeys,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ValidTypes = [AccessTokenIssuer.TokenType],
            ClockSkew = options.ClockSkew,
            NameClaimType = "sub",
            RoleClaimType = AccessTokenIssuer.ClaimTypeRole,
        };
    }
}
