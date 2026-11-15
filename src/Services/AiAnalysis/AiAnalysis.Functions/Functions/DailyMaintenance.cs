using AiAnalysis.Application.Maintenance;
using Microsoft.Azure.Functions.Worker;

namespace AiAnalysis.Functions.Functions;

/// <summary>
/// The daily run at 00:15 UTC. It opens the database only when the marker blob or an Event Grid dead letter says there is work, so an idle
/// service never wakes the serverless database (the free amount). It is the only timer of the service and the only scheduled caller.
/// </summary>
public sealed class DailyMaintenance(DailyMaintenanceHandler handler)
{
    /// <summary>The NCRONTAB schedule (UTC): 00:15 every day.</summary>
    public const string Schedule = "0 15 0 * * *";

    [Function(nameof(DailyMaintenance))]
    public Task RunAsync([TimerTrigger(Schedule)] TimerInfo timer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(timer);

        return handler.RunAsync(cancellationToken);
    }
}
