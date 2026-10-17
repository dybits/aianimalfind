using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// Readiness check: healthy when the Main database is reachable. The probe failure is logged (and attached to the result) so
/// firewall and sign-in problems can be diagnosed, while the result description stays fixed and the <c>/health</c> response
/// contains the status only. Nothing calls it on a schedule (it would keep the serverless database awake).
/// </summary>
public sealed partial class MainDatabaseHealthCheck(IMainDatabaseProbe probe, ILogger<MainDatabaseHealthCheck> logger) : IHealthCheck
{
    /// <summary>The name under which the check is registered.</summary>
    public const string Name = "main-db";

    internal const string UnreachableDescription = "Database unreachable";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            return await probe.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy("Database reachable")
                : HealthCheckResult.Unhealthy(UnreachableDescription);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogProbeFailed(logger, exception);
            return HealthCheckResult.Unhealthy(UnreachableDescription, exception);
        }
    }

    [LoggerMessage(EventId = 8003, Level = LogLevel.Warning, Message = "The Main database readiness probe failed.")]
    private static partial void LogProbeFailed(ILogger logger, Exception exception);
}
