using Main.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Main.Api.Hosting;

/// <summary>
/// Configures JwtBearer for Auth's access tokens: the rules of <see cref="AuthenticationSetup.CreateValidationParameters(MainJwtOptions)"/>, claims
/// kept as in the token (no mapping), no error description in the challenge, no token kept after validation, and the key set read
/// from Auth's JWKS document through a cached <c>ConfigurationManager</c>. The same class configures the <c>Internal</c> scheme of the
/// service token (FEAT-010): the same rules with the internal audience, and the <b>same</b> key manager, so there is one key cache.
/// </summary>
internal sealed class ConfigureJwtBearerOptions(
    IOptions<MainJwtOptions> jwt,
    IOptions<AuthApiOptions> authApi,
    AuthJwksRetriever retriever,
    IDocumentRetriever documents) : IConfigureNamedOptions<JwtBearerOptions>
{
    private readonly object _gate = new();
    private ConfigurationManager<OpenIdConnectConfiguration>? _keys;

    public void Configure(JwtBearerOptions options) => Configure(JwtBearerDefaults.AuthenticationScheme, options);

    public void Configure(string? name, JwtBearerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var internalScheme = name == InternalAuthentication.Scheme;
        if (name != JwtBearerDefaults.AuthenticationScheme && !internalScheme)
        {
            return;
        }

        options.MapInboundClaims = false;
        options.SaveToken = false;

        // The 401 challenge carries no error description (no reason why a token was rejected, no key ids or issuers).
        options.IncludeErrorDetails = false;
        options.TokenValidationParameters = internalScheme
            ? InternalAuthentication.CreateValidationParameters(jwt.Value)
            : AuthenticationSetup.CreateValidationParameters(jwt.Value);

        // A token with a key id that the cached set does not know triggers one refresh (rate limited by RefreshInterval).
        options.RefreshOnIssuerKeyNotFound = true;
        options.ConfigurationManager = SharedKeys();

        options.Events = new JwtBearerEvents
        {
            OnAuthenticationFailed = KeysUnavailableChallenge.OnAuthenticationFailedAsync,
            OnChallenge = KeysUnavailableChallenge.OnChallengeAsync,
            OnForbidden = KeysUnavailableChallenge.OnForbiddenAsync,
        };
    }

    /// <summary>The one key manager (and so the one JWKS cache) of both schemes, created on first use.</summary>
    private ConfigurationManager<OpenIdConnectConfiguration> SharedKeys()
    {
        lock (_gate)
        {
            return _keys ??= AuthenticationSetup.CreateConfigurationManager(authApi.Value.BaseUrl!, retriever, documents);
        }
    }
}
