using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Auth.Account;
using AIAnimalFind.Web.Auth.Users;
using AIAnimalFind.Web.Components;
using AIAnimalFind.Web.Hosting.ColdStart;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.Places;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using SessionOptions = AIAnimalFind.Web.Auth.SessionOptions;

namespace AIAnimalFind.Web.Hosting;

/// <summary>Composition of the Web host (design section 2.2). <c>Program.cs</c> only calls these methods.</summary>
internal static class WebHostingExtensions
{
    /// <summary>The largest request body Web accepts: forms plus the antiforgery token.</summary>
    internal const long MaxRequestBodyBytes = 32 * 1024;

    public static void ConfigureLogging(this ILoggingBuilder logging)
    {
        ArgumentNullException.ThrowIfNull(logging);

        logging.ClearProviders();
        logging.AddJsonConsole(options =>
        {
            options.IncludeScopes = true;
            options.UseUtcTimestamp = true;
            options.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
        });
    }

    public static void ConfigureKestrel(KestrelServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.AddServerHeader = false;
        options.Limits.MaxRequestBodySize = MaxRequestBodyBytes;
    }

    public static IServiceCollection AddWeb(this IServiceCollection services, IConfiguration configuration, IHostEnvironment? environment = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton(TimeProvider.System);
        services.AddWebForwardedHeaders(configuration);
        services.AddWebHealthChecks();
        services.AddRazorComponents();

        services.AddOptions<AuthApiOptions>()
            .Bind(configuration.GetSection(AuthApiOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AuthApiOptions>, AuthApiOptionsValidator>();

        services.AddOptions<SessionOptions>()
            .Bind(configuration.GetSection(SessionOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<SessionOptions>, SessionOptionsValidator>();

        services.AddOptions<AccountRemovalOptions>()
            .Bind(configuration.GetSection(AccountRemovalOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AccountRemovalOptions>, AccountRemovalOptionsValidator>();

        services.AddOptions<GoogleOptions>()
            .Bind(configuration.GetSection(GoogleOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<GoogleOptions>, GoogleOptionsValidator>();

        services.AddOptions<MapOptions>()
            .Bind(configuration.GetSection(MapOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<MapOptions>, MapOptionsValidator>();

        services.AddOptions<GeocodingOptions>()
            .Bind(configuration.GetSection(GeocodingOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<GeocodingOptions>, GeocodingOptionsValidator>();

        services.AddWebDataProtection(configuration, environment);

        services.AddOptions<MainApiOptions>()
            .Bind(configuration.GetSection(MainApiOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<MainApiOptions>, MainApiOptionsValidator>();

        services.AddColdStart(configuration);
        services.AddAuthApiClient();
        services.AddMainApiClient();
        services.AddAuthUsersClient();
        services.AddAuthAccountClient();
        services.AddSessionAuthentication();
        services.AddPlaceSearch();

        return services;
    }

    /// <summary>
    /// Cold-start handling (ADR-0031): the options, the shared gate and waker (singletons) and the wait budget of one request (scoped). Nothing here
    /// connects to anything.
    /// </summary>
    internal static IServiceCollection AddColdStart(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<ColdStartOptions>()
            .Bind(configuration.GetSection(ColdStartOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ColdStartOptions>, ColdStartOptionsValidator>();
        services.TryAddSingleton<RecentListingsCache>();
        services.AddSingleton<ColdStartGate>();
        services.AddSingleton<ColdStartWaker>();
        services.AddScoped<ColdStartDeadline>();
        services.AddScoped<ColdStartContext>();

        return services;
    }

    /// <summary>
    /// The typed client for Main (ADR-0014): no cookies, no redirects, no retry or resilience handler, one timeout per call, a 256 KB
    /// JSON cap, the session's access token for a signed-in person and the browser address as <c>X-Forwarded-For</c>.
    /// </summary>
    internal static IServiceCollection AddMainApiClient(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.TryAddTransient<ClientIpForwardingHandler>();
        services.AddScoped<ISessionAccessToken, SessionAccessToken>();
        services.AddScoped<MainResultNavigation>();
        services.AddSingleton<ListingInputValidator>();

        // FEAT-011: the "Contact requests (n)" menu entry; the number is kept for 60 seconds per session.
        services.AddSingleton<ContactBadgeCache>();
        services.AddScoped<IContactBadge, ContactBadge>();

        // FEAT-014: the newest listings on Home; one shared answer per instance for 60 seconds, filled by an anonymous call.
        services.AddSingleton<RecentListingsCache>();
        services.AddScoped<IRecentListings, RecentListings>();

        // FEAT-035: "other animals near here" under a listing page; no cache, its own 1.5 second limit.
        services.AddScoped<INearbyListings, NearbyListingsReader>();

        services.AddHttpClient<IMainApiClient, MainApiClient>((provider, client) =>
                MainApiClient.Configure(client, provider.GetRequiredService<IOptions<MainApiOptions>>().Value))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                UseCookies = false,
                AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            })
            .AddHttpMessageHandler<ClientIpForwardingHandler>();

        return services;
    }

    /// <summary>
    /// The typed client for the Admin role API of Auth: same handler settings as the other clients, the signed-in Admin's session token
    /// as Bearer, a 64 KB cap. Reuses <see cref="AuthApiOptions"/> (no new key) and does not depend on the order of the registrations.
    /// </summary>
    internal static IServiceCollection AddAuthUsersClient(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.TryAddTransient<ClientIpForwardingHandler>();
        services.TryAddScoped<ISessionAccessToken, SessionAccessToken>();

        services.AddHttpClient<IAuthUsersClient, AuthUsersClient>((provider, client) =>
                AuthUsersClient.Configure(client, provider.GetRequiredService<IOptions<AuthApiOptions>>().Value))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                UseCookies = false,
                AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            })
            .AddHttpMessageHandler<ClientIpForwardingHandler>();

        return services;
    }

    /// <summary>
    /// The typed client for the account deletion of Auth (FEAT-010): same handler settings as the other clients, the signed-in person's session
    /// token as Bearer, a 64 KB cap. Reuses <see cref="AuthApiOptions"/> (no new key; <c>AuthApi:Timeout</c> must stay at 30 seconds or more) and
    /// does not depend on the order of the registrations.
    /// </summary>
    internal static IServiceCollection AddAuthAccountClient(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.TryAddTransient<ClientIpForwardingHandler>();
        services.TryAddScoped<ISessionAccessToken, SessionAccessToken>();

        services.AddHttpClient<IAuthAccountClient, AuthAccountClient>((provider, client) =>
                AuthAccountClient.Configure(client, provider.GetRequiredService<IOptions<AuthApiOptions>>().Value))
            .ConfigurePrimaryHttpMessageHandler(CreateAccountHandler)
            .AddHttpMessageHandler<ClientIpForwardingHandler>();

        return services;
    }

    /// <summary>The primary handler of the account client: no cookie, no redirect.</summary>
    internal static SocketsHttpHandler CreateAccountHandler() => new()
    {
        UseCookies = false,
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(15),
    };

    /// <summary>
    /// The typed client for Auth (design section 3.3): no cookies, no redirects, no retry or resilience handler, one timeout per
    /// call, a 64 KB response cap, and the browser address forwarded as <c>X-Forwarded-For</c>.
    /// </summary>
    internal static IServiceCollection AddAuthApiClient(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddTransient<ClientIpForwardingHandler>();

        services.AddHttpClient<IAuthApiClient, AuthApiClient>((provider, client) =>
                AuthApiClient.Configure(client, provider.GetRequiredService<IOptions<AuthApiOptions>>().Value))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                UseCookies = false,
                AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            })
            .AddHttpMessageHandler<ClientIpForwardingHandler>();

        return services;
    }

    /// <summary>
    /// Validates the options now, before the host runs, so a configuration mistake ends the start with the value-free line
    /// and exit code 1 (the options are otherwise only validated when the host starts).
    /// </summary>
    public static void EnsureOptionsAreValid(this IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _ = services.GetRequiredService<IOptions<AuthApiOptions>>().Value;
        _ = services.GetRequiredService<IOptions<MainApiOptions>>().Value;
        _ = services.GetRequiredService<IOptions<ColdStartOptions>>().Value;
        _ = services.GetRequiredService<IOptions<SessionOptions>>().Value;
        _ = services.GetRequiredService<IOptions<AccountRemovalOptions>>().Value;
        _ = services.GetRequiredService<IOptions<GoogleOptions>>().Value;
        _ = services.GetRequiredService<IOptions<MapOptions>>().Value;
        _ = services.GetRequiredService<IOptions<GeocodingOptions>>().Value;
        _ = services.GetRequiredService<IOptions<WebDataProtectionOptions>>().Value;
    }

    public static WebApplication UseWeb(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        ForwardedHeadersSetup.WarnIfNoTrustedProxy(
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("AIAnimalFind.Web.ForwardedHeaders"),
            app.Environment,
            app.Configuration);
        ForwardedHeadersSetup.LogTrustedSummary(
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("AIAnimalFind.Web.ForwardedHeaders"),
            app.Configuration);

        // First of all (FEAT-018, ADR-0028): behind the Container Apps ingress the scheme, the secure cookies, the https redirect, HSTS and the
        // client address that is forwarded to the gateway all depend on the corrected request.
        app.UseForwardedHeaders();

        // Order of design section 2.2. HSTS (outside Development) is part of the security headers.
        app.UseMiddleware<SecurityHeadersMiddleware>();

        // Right after the headers and before everything that can answer on its own (redirect to https, the login redirect of a
        // protected page, error pages): no response of this app is cached unless an endpoint chose a cache policy itself.
        app.UseMiddleware<NoStoreMiddleware>();
        app.UseExceptionHandler("/error", createScopeForErrors: true);
        app.UseHttpsRedirection();
        app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

        app.UseAuthentication();
        app.UseAuthorization();

        // After authentication and authorization (an anonymous request never gets the large limit) and before the antiforgery check
        // reads the form (ADR-0014).
        app.UseMiddleware<UploadBodySizeMiddleware>();
        app.UseAntiforgery();
        app.UseMiddleware<AntiforgeryFailureMiddleware>();

        app.MapWebHealthChecks();
        app.MapStaticAssets();
        app.MapRazorComponents<App>();
        app.MapSignOut();
        app.MapEmailVerification();
        app.MapListingPhotoProxy();
        app.MapContactAnswers();
        app.MapMatchEmails();
        app.MapPlaceSearch();
        app.MapWakeStatus();

        // The Google sign-in endpoint exists only when Google sign-in is switched on (it is also off in every environment without the setting).
        if (app.Services.GetRequiredService<IOptions<GoogleOptions>>().Value.Enabled)
        {
            app.MapGoogleSignIn();
        }

        return app;
    }
}
