using Auth.Infrastructure.Tokens;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;

namespace Auth.Api.Hosting;

/// <summary>
/// Configures JwtBearer to validate Auth's own access tokens with the in-process key set (no HTTP call to itself):
/// RS256 only, <c>typ=at+jwt</c>, issuer, audience and lifetime required, claims kept as in the token (no mapping).
/// </summary>
internal sealed class ConfigureJwtBearerOptions(IOptions<JwtOptions> jwt, ISigningKeyProvider keys) : IConfigureNamedOptions<JwtBearerOptions>
{
    public void Configure(JwtBearerOptions options) => Configure(JwtBearerDefaults.AuthenticationScheme, options);

    public void Configure(string? name, JwtBearerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (name != JwtBearerDefaults.AuthenticationScheme)
        {
            return;
        }

        options.MapInboundClaims = false;
        options.SaveToken = false;

        // The 401 challenge carries no error description (no reason why a token was rejected, no key ids or issuers).
        options.IncludeErrorDetails = false;
        options.TokenValidationParameters = JwtValidationParametersFactory.Create(jwt.Value, keys);
    }
}
