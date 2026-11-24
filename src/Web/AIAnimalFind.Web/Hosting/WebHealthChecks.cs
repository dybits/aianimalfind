using Microsoft.AspNetCore.Diagnostics.HealthChecks;

namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// Liveness of Web (FEAT-018, ADR-0028): <c>/alive</c> is the only probe endpoint and the one the platform ingress asks (startup, liveness and
/// readiness all use it). It runs no check at all, so it never calls Auth or Main and never wakes a database (Azure SQL stays paused while idle).
/// The answer is the plain text <c>Healthy</c> with no version, host or setting in it. Web has no <c>/health</c> on purpose: it has no dependency of
/// its own to report on.
/// </summary>
internal static class WebHealthChecks
{
    internal const string LivePath = "/alive";

    /// <summary>Liveness runs no check at all.</summary>
    internal static HealthCheckOptions LiveOptions => new() { Predicate = _ => false };

    public static IServiceCollection AddWebHealthChecks(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddHealthChecks();
        return services;
    }

    public static IEndpointRouteBuilder MapWebHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // AllowAnonymous: the platform probe has no credentials and the answer carries no data. The health check middleware itself answers
        // with "Cache-Control: no-store, no-cache".
        endpoints.MapHealthChecks(LivePath, LiveOptions).AllowAnonymous();

        return endpoints;
    }
}
