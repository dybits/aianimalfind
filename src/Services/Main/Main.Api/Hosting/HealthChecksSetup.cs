using Main.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Main.Api.Hosting;

/// <summary>
/// Liveness (<c>/alive</c>, no checks) and readiness (<c>/health</c>, database) endpoints. Responses are the default plain-text
/// status in every environment, so no internals are disclosed. Nothing polls them: a probe would keep the serverless database awake.
/// </summary>
internal static class HealthChecksSetup
{
    internal const string ReadyTag = "ready";
    internal const string ReadyPath = "/health";
    internal const string LivePath = "/alive";
    internal static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Readiness (<c>/health</c>): runs every check tagged <c>ready</c>; an unhealthy result is a 503.</summary>
    internal static HealthCheckOptions ReadyOptions => new()
    {
        Predicate = IsReadinessCheck,
        ResultStatusCodes =
        {
            [HealthStatus.Healthy] = StatusCodes.Status200OK,
            [HealthStatus.Degraded] = StatusCodes.Status200OK,
            [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable,
        },
    };

    /// <summary>Liveness (<c>/alive</c>): runs no check at all, so it answers 200 while the process is up.</summary>
    internal static HealthCheckOptions LiveOptions => new() { Predicate = _ => false };

    public static IServiceCollection AddMainHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddCheck<MainDatabaseHealthCheck>(
                MainDatabaseHealthCheck.Name,
                failureStatus: HealthStatus.Unhealthy,
                tags: [ReadyTag],
                timeout: CheckTimeout);

        return services;
    }

    public static IEndpointRouteBuilder MapMainHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // AllowAnonymous (BR-1): orchestrators and developers probe these endpoints without credentials.
        endpoints.MapHealthChecks(ReadyPath, ReadyOptions)
            .AllowAnonymous()
            .ExcludeFromDescription();

        endpoints.MapHealthChecks(LivePath, LiveOptions)
            .AllowAnonymous() // Liveness probe: no data, no check.
            .ExcludeFromDescription();

        return endpoints;
    }

    internal static bool IsReadinessCheck(HealthCheckRegistration registration) => registration.Tags.Contains(ReadyTag);
}
