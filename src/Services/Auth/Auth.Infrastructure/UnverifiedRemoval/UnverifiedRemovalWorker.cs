using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.UnverifiedRemoval;

/// <summary>
/// Runs <see cref="UnverifiedRemovalPass"/> while Auth is awake (FEAT-040, ADR-0043; the pattern of <c>ListingRetentionWorker</c> and
/// <c>ErasureDeliveryRetrier</c>). It starts 90 seconds after the process starts (the start-up reads and migrations come first), then waits for the time the
/// pass names: the claim row makes "one run in 20 hours" true with several replicas and many restarts. There is no timer that wakes a sleeping service and no
/// endpoint that starts a pass: the worker only runs where the process is already running. <c>Mode = Off</c> ends the worker at once: it never touches the database.
/// A pass that throws is logged by exception type and tried again in an hour; the loop ends only with the host.
/// </summary>
public sealed class UnverifiedRemovalWorker(
    IServiceScopeFactory scopes,
    IOptions<UnverifiedRemovalOptions> options,
    TimeProvider time,
    ILogger<UnverifiedRemovalWorker> logger) : BackgroundService
{
    /// <summary>The wait before the first pass.</summary>
    internal static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(90);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Value.Mode == UnverifiedRemovalMode.Off)
        {
            return;
        }

        try
        {
            // Do not hold up the start of the host.
            await Task.Yield();
            await Task.Delay(StartDelay, time, stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                var wait = await RunPassSafelyAsync(stoppingToken);
                await Task.Delay(wait, time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
    }

    /// <summary>One pass in a fresh scope; a failure is logged by type and never thrown (cancellation excepted). Returns how long to wait.</summary>
    internal async Task<TimeSpan> RunPassSafelyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<UnverifiedRemovalPass>().RunAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Type only, never the message: it could hold an address or a connection detail.
            UnverifiedRemovalLog.Failed(logger, "pass", exception.GetType().Name);
            return UnverifiedRemovalPass.RetryInterval;
        }
    }
}
