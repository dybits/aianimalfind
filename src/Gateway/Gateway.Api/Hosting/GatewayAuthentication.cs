using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Gateway.Api.Hosting;

/// <summary>
/// Registers JWT bearer authentication for the access tokens of Auth and the gateway policies. The rules are the ones the services
/// apply (RS256 only, <c>typ=at+jwt</c>, issuer, audience, lifetime, key by <c>kid</c>), so a token the gateway lets through is a token
/// the service accepts. The keys are read lazily from the JWKS document of Auth: the gateway starts without Auth and without any secret.
/// </summary>
internal static partial class GatewayAuthentication
{
    /// <summary>The <c>typ</c> header of the access tokens of Auth (RFC 9068).</summary>
    internal const string AccessTokenType = "at+jwt";

    /// <summary>The <c>HttpContext.Items</c> key set when the key retrieval failed for this request.</summary>
    internal const string KeysUnavailableItemKey = "Gateway.AuthKeysUnavailable";

    /// <summary>The key set is refreshed at most this often by itself.</summary>
    internal static readonly TimeSpan AutomaticRefreshInterval = TimeSpan.FromHours(6);

    /// <summary>A token with an unknown key id may trigger a refresh at most this often (a forged <c>kid</c> must not hammer Auth).</summary>
    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(5);

    public static IServiceCollection AddGatewayAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<GatewayJwtOptions>()
            .Bind(configuration.GetSection(GatewayJwtOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<GatewayJwtOptions>, GatewayJwtOptionsValidator>();

        services.AddHttpClient(AuthJwksDocumentRetriever.ClientName, client =>
            {
                client.Timeout = Timeout.InfiniteTimeSpan;
                client.MaxResponseContentBufferSize = AuthJwksDocumentRetriever.MaxDocumentBytes;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddSingleton<IDocumentRetriever, AuthJwksDocumentRetriever>();
        services.AddSingleton<AuthKeysState>();
        services.AddSingleton<AuthJwksRetriever>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddSingleton<IConfigureOptions<JwtBearerOptions>, ConfigureGatewayJwtBearerOptions>();
        services.AddAuthorization(GatewayPolicies.Configure);

        return services;
    }

    /// <summary>The validation rules. They mirror <c>Main.Api</c> and <c>Auth.Api</c> on purpose.</summary>
    internal static TokenValidationParameters CreateValidationParameters(GatewayJwtOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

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
            TryAllIssuerSigningKeys = false,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ValidTypes = [AccessTokenType],
            ClockSkew = options.ClockSkew,
            NameClaimType = "sub",
            RoleClaimType = "role",
        };
    }

    /// <summary>
    /// A failure to obtain the keys is not a failed login: the request carries on without a user. An open route is proxied as usual
    /// (the service answers), a protected one answers 503 in <see cref="OnChallengeAsync"/>.
    /// </summary>
    internal static Task OnAuthenticationFailedAsync(AuthenticationFailedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var state = context.HttpContext.RequestServices.GetRequiredService<AuthKeysState>();
        if (!IsKeysUnavailable(context.Exception, state))
        {
            return Task.CompletedTask;
        }

        context.HttpContext.Items[KeysUnavailableItemKey] = true;
        var logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Gateway.Api.Authentication");
        LogKeysUnavailable(logger);

        context.NoResult();
        return Task.CompletedTask;
    }

    /// <summary>The 401 of the gateway is never cached; when the keys are unavailable the answer is 503 with <c>Retry-After</c>.</summary>
    internal static async Task OnChallengeAsync(JwtBearerChallengeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.HttpContext.Response.Headers.CacheControl = GatewayProblems.NoStore;

        if (!context.HttpContext.Items.ContainsKey(KeysUnavailableItemKey))
        {
            return;
        }

        context.HandleResponse();
        await GatewayProblems.WriteKeysUnavailableAsync(context.HttpContext);
    }

    /// <summary>A refused permission (403) is never cached either.</summary>
    internal static Task OnForbiddenAsync(ForbiddenContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.HttpContext.Response.Headers.CacheControl = GatewayProblems.NoStore;
        return Task.CompletedTask;
    }

    /// <summary>
    /// True when the token could not be judged because there are no keys: the exception, or one of its causes, is the failed fetch, or
    /// the handler reports "signing key not found" while no key set was ever read (it swallows the fetch failure itself).
    /// </summary>
    internal static bool IsKeysUnavailable(Exception? exception, AuthKeysState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (exception is SecurityTokenSignatureKeyNotFoundException && !state.Loaded)
        {
            return true;
        }

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is AuthKeysUnavailableException)
            {
                return true;
            }
        }

        return false;
    }

    [LoggerMessage(EventId = 9001, Level = LogLevel.Warning, Message = "The signing keys of Auth could not be fetched; protected routes answer 503 until they can.")]
    private static partial void LogKeysUnavailable(ILogger logger);
}

/// <summary>Configures JwtBearer: claims kept as in the token, no error description in the challenge, no token kept after validation.</summary>
internal sealed class ConfigureGatewayJwtBearerOptions(
    IOptions<GatewayJwtOptions> jwt,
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
        options.IncludeErrorDetails = false;
        options.TokenValidationParameters = GatewayAuthentication.CreateValidationParameters(jwt.Value);
        options.RefreshOnIssuerKeyNotFound = true;
        options.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(jwt.Value.JwksUrl, retriever, documents)
        {
            AutomaticRefreshInterval = GatewayAuthentication.AutomaticRefreshInterval,
            RefreshInterval = GatewayAuthentication.RefreshInterval,
        };

        options.Events = new JwtBearerEvents
        {
            OnAuthenticationFailed = GatewayAuthentication.OnAuthenticationFailedAsync,
            OnChallenge = GatewayAuthentication.OnChallengeAsync,
            OnForbidden = GatewayAuthentication.OnForbiddenAsync,
        };
    }
}
