using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Transforms;

namespace Gateway.Api.Hosting;

/// <summary>Composition of the API gateway: the single entry point of Web to the Auth and Main services.</summary>
internal static class GatewayHostingExtensions
{
    /// <summary>
    /// The largest request body passed on: a little above the limit of Main for a listing with photos (30 MiB), so the 413 answer of
    /// Main is the one a caller sees.
    /// </summary>
    internal const long MaxRequestBodyBytes = 32L * 1024 * 1024;

    internal const string ProxySectionName = "ReverseProxy";

    public static IServiceCollection AddGateway(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddGatewayProblemDetails();
        services.AddGatewayForwardedHeaders(configuration);
        services.AddGatewayAuthentication(configuration);
        services.AddGatewayRateLimiting(configuration);
        services.AddGatewayResilience(configuration);
        services.AddHealthChecks();

        // Routes and clusters come from the ReverseProxy section. The one transform: the services receive exactly one X-Forwarded-For
        // value, the client address the gateway has established (never a list a caller could extend), and the real scheme.
        services.AddReverseProxy()
            .LoadFromConfig(configuration.GetSection(ProxySectionName))
            .AddTransforms(context => context.AddXForwarded(ForwardedTransformActions.Set));

        return services;
    }

    public static void ConfigureKestrel(KestrelServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.AddServerHeader = false;
        options.Limits.MaxRequestBodySize = MaxRequestBodyBytes;
    }

    /// <summary>Resolves the options (so their validators run) and checks the proxy configuration, before the first request.</summary>
    public static void EnsureGatewayConfigurationIsValid(this IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _ = services.GetRequiredService<IOptions<GatewayJwtOptions>>().Value;
        _ = services.GetRequiredService<IOptions<GatewayRateLimitingOptions>>().Value;
        _ = services.GetRequiredService<IOptions<GatewayResilienceOptions>>().Value;
        _ = services.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;

        ProxyConfigurationGuard.EnsureValid(services.GetRequiredService<IProxyConfigProvider>().GetConfig());
    }

    /// <summary>
    /// The middleware order: forwarded headers first (so the rate limiter sees the real client IP), then error handling,
    /// authentication, the rate limiter and authorization. Authorization stays after the limiter, so denied calls are throttled too.
    /// </summary>
    public static WebApplication UseGateway(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        ForwardedHeadersSetup.WarnIfNoTrustedProxy(
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Gateway.Api.ForwardedHeaders"),
            app.Environment,
            app.Configuration);
        ForwardedHeadersSetup.LogTrustedSummary(
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Gateway.Api.ForwardedHeaders"),
            app.Configuration);

        app.UseGatewayMiddleware();

        return app;
    }

    /// <summary>The proxy routes. An unreachable service is answered with a ProblemDetails body instead of an empty 502.</summary>
    public static IEndpointRouteBuilder MapGatewayProxy(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapReverseProxy(proxy => proxy.Use(async (context, next) =>
        {
            await next(context);
            await GatewayProblems.WriteProxyErrorAsync(context);
        }));

        return endpoints;
    }

    /// <summary>The middleware of the gateway in its order, without the endpoints (the unit tests run exactly this pipeline).</summary>
    internal static IApplicationBuilder UseGatewayMiddleware(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseForwardedHeaders();
        app.UseExceptionHandler();
        app.UseRouting();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();

        return app;
    }
}

/// <summary>Turns a configuration failure at start-up into one value-free line.</summary>
internal static class GatewayStartupFailure
{
    public static bool TryDescribe(Exception exception, out string message)
    {
        switch (exception)
        {
            case OptionsValidationException options:
                message = string.Join(" ", options.Failures);
                return true;
            case GatewayConfigurationException configuration:
                message = configuration.Message;
                return true;
            default:
                message = string.Empty;
                return false;
        }
    }
}
