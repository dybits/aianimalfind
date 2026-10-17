using Main.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;

namespace Main.Api.Hosting;

/// <summary>
/// Configures JwtBearer for Auth's access tokens: the rules of <see cref="AuthenticationSetup.CreateValidationParameters"/>, claims
/// kept as in the token (no mapping), no error description in the challenge, no token kept after validation, and the key set read
/// from Auth's JWKS document through a cached <c>ConfigurationManager</c>.
/// </summary>
internal sealed class ConfigureJwtBearerOptions(
    IOptions<MainJwtOptions> jwt,
    IOptions<AuthApiOptions> authApi,
    AuthJwksRetriever retriever,
    IDocumentRetriever documents) : IConfigureNamedOptions<JwtBearerOptions>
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
        options.TokenValidationParameters = AuthenticationSetup.CreateValidationParameters(jwt.Value);

        // A token with a key id that the cached set does not know triggers one refresh (rate limited by RefreshInterval).
        options.RefreshOnIssuerKeyNotFound = true;
        options.ConfigurationManager = AuthenticationSetup.CreateConfigurationManager(authApi.Value.BaseUrl!, retriever, documents);

        options.Events = new JwtBearerEvents
        {
            OnAuthenticationFailed = KeysUnavailableChallenge.OnAuthenticationFailedAsync,
            OnChallenge = KeysUnavailableChallenge.OnChallengeAsync,
            OnForbidden = KeysUnavailableChallenge.OnForbiddenAsync,
        };
    }
}
