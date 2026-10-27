using Main.Api.Hosting.Authorization;
using Main.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Main.Api.Hosting;

/// <summary>
/// Registers JWT bearer authentication for Auth's access tokens (ADR-0012 section 1) and the authorization policies. The signing keys
/// are not configuration: they are read lazily from Auth's JWKS document, so Main starts without Auth and without any secret.
/// </summary>
internal static class AuthenticationSetup
{
    /// <summary>The <c>typ</c> header of Auth's access tokens (RFC 9068).</summary>
    internal const string AccessTokenType = "at+jwt";

    /// <summary>The key set is refreshed at most this often by itself.</summary>
    internal static readonly TimeSpan AutomaticRefreshInterval = TimeSpan.FromHours(6);

    /// <summary>A token with an unknown key id may trigger a refresh at most this often (a forged <c>kid</c> must not hammer Auth).</summary>
    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(5);

    public static IServiceCollection AddMainJwtAuthentication(this IServiceCollection services)
    {
        // Two schemes (FEAT-010): the user scheme for Auth's access tokens, and "Internal" for the service token Auth sends to the
        // internal routes. Both are configured by ConfigureJwtBearerOptions and share one cached key set.
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer()
            .AddJwtBearer(InternalAuthentication.Scheme, _ => { });

        services.AddSingleton<IConfigureOptions<JwtBearerOptions>, ConfigureJwtBearerOptions>();
        services.AddSingleton<IAuthorizationHandler, InternalCallerHandler>();
        services.AddScoped<IAuthorizationHandler, CurrentStaffRoleHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, StaffUnavailableResultHandler>();
        services.AddAuthorization(MainPolicies.Configure);

        return services;
    }

    /// <summary>
    /// The validation rules: RS256 only, <c>typ=at+jwt</c>, issuer, audience, lifetime and signature are required. The same rules as
    /// Auth applies to its own tokens, so a token that Auth accepts is accepted here and nothing else is.
    /// </summary>
    internal static TokenValidationParameters CreateValidationParameters(MainJwtOptions options) =>
        CreateValidationParameters(options, options?.Audience);

    /// <summary>The same rules with a given audience (the user scheme and the internal scheme differ only in it).</summary>
    internal static TokenValidationParameters CreateValidationParameters(MainJwtOptions options, string? audience)
    {
        ArgumentNullException.ThrowIfNull(options);

        return new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = options.Issuer,
            ValidateAudience = true,
            ValidAudience = audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,

            // A token is matched to its key by "kid" only: no key id, or an unknown one, is "key not found" (and triggers one refresh).
            TryAllIssuerSigningKeys = false,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ValidTypes = [AccessTokenType],
            ClockSkew = options.ClockSkew,
            NameClaimType = "sub",
            RoleClaimType = "role",
        };
    }

    /// <summary>The lazily fetched, cached key set: nothing is requested before the first token needs a key.</summary>
    internal static ConfigurationManager<OpenIdConnectConfiguration> CreateConfigurationManager(
        string authBaseUrl,
        AuthJwksRetriever retriever,
        IDocumentRetriever documents) =>
        new(AuthJwksDocumentRetriever.JwksUri(authBaseUrl).AbsoluteUri, retriever, documents)
        {
            AutomaticRefreshInterval = AutomaticRefreshInterval,
            RefreshInterval = RefreshInterval,
        };
}
