using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Gateway.Api.Hosting;

/// <summary>
/// Liveness (<c>/alive</c>) and readiness (<c>/health</c>) of the gateway itself. The gateway has no database and no dependency of its
/// own, so both answer 200 while the process is up; the health of a service is asked from that service. The responses are the default
/// plain-text status, so no internals are disclosed. The <c>/health</c> and <c>/alive</c> endpoints of the services are not proxied.
/// </summary>
internal static class GatewayHealthChecks
{
    internal const string ReadyPath = "/health";
    internal const string LivePath = "/alive";

    /// <summary>Liveness runs no check at all.</summary>
    internal static HealthCheckOptions LiveOptions => new() { Predicate = _ => false };

    /// <summary>Readiness: an unhealthy result is a 503.</summary>
    internal static HealthCheckOptions ReadyOptions => new()
    {
        ResultStatusCodes =
        {
            [HealthStatus.Healthy] = StatusCodes.Status200OK,
            [HealthStatus.Degraded] = StatusCodes.Status200OK,
            [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable,
        },
    };

    public static IEndpointRouteBuilder MapGatewayHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // AllowAnonymous: orchestrators and developers probe these endpoints without credentials; they return no data.
        endpoints.MapHealthChecks(ReadyPath, ReadyOptions).AllowAnonymous();
        endpoints.MapHealthChecks(LivePath, LiveOptions).AllowAnonymous();

        return endpoints;
    }
}
