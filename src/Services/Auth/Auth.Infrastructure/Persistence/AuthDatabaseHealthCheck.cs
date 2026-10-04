using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Auth.Infrastructure.Persistence;

/// <summary>
/// Readiness check: healthy when the Auth database is reachable. The result carries a fixed description only,
/// never an exception or connection details.
/// </summary>
public sealed class AuthDatabaseHealthCheck(IAuthDatabaseProbe probe) : IHealthCheck
{
    /// <summary>The name under which the check is registered.</summary>
    public const string Name = "auth-db";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            return await probe.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy("Database reachable")
                : HealthCheckResult.Unhealthy("Database unreachable");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Database unreachable");
        }
    }
}
