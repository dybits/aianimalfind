using Main.Application.Email;
using Main.Application.MatchEmails;
using Main.Application.Observability;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Infrastructure.MatchEmails;

/// <summary>
/// Plans the match e-mails (FEAT-025, ADR-0037), the same way the e-mail dispatcher sends: one pass at start-up, then a pass every
/// <see cref="MatchEmailOptions.PollInterval"/> while Main is awake, or at once when a chip-bearing save signals. A pass that finds nothing new ends before it
/// opens the database (the listing of the result documents is Blob Storage only), so a paused serverless database is not woken for nothing. A pass that fails
/// is repeated after the first e-mail backoff step; the planner never stops on its own and never affects saving a listing.
/// </summary>
public sealed class MatchMailPlanner(
    IServiceScopeFactory scopes,
    MatchMailSignal signal,
    IOptions<MatchEmailOptions> options,
    IOptions<EmailOptions> emailOptions,
    TimeProvider time,
    ILogger<MatchMailPlanner> logger) : BackgroundService
{
    /// <summary>The shortest wait between two passes, so a signal storm cannot make the loop spin.</summary>
    internal static readonly TimeSpan MinimumGap = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Do not hold up the start of the host with the first pass.
        await Task.Yield();

        if (!options.Value.Enabled)
        {
            return;
        }

        var chipSignalled = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan wait;
            try
            {
                await RunPassAsync(chipSignalled, stoppingToken);
                wait = options.Value.PollInterval;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // Type only, never the message. The next pass repeats the chip sweep: the ledger keeps what was already recorded.
                MainLog.MatchPlannerFailed(logger, exception.GetType().Name);
                wait = emailOptions.Value.BackoffAfter(1);
            }

            try
            {
                chipSignalled = await WaitAsync(wait, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>One pass in a fresh scope.</summary>
    internal async Task RunPassAsync(bool chipSignalled, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMatchMailPass>().RunPassAsync(chipSignalled, cancellationToken);
    }

    /// <summary>Waits for the signal or the delay; true when the signal came first.</summary>
    private async Task<bool> WaitAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        if (delay < MinimumGap)
        {
            delay = MinimumGap;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var signalled = signal.WaitAsync(linked.Token);
        var elapsed = Task.Delay(delay, time, linked.Token);
        var first = await Task.WhenAny(signalled, elapsed);
        var woken = ReferenceEquals(first, signalled) && signalled.IsCompletedSuccessfully;
        await linked.CancelAsync();

        // Observe the task that lost the race.
        try
        {
            await Task.WhenAll(signalled, elapsed);
        }
        catch (OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        return woken;
    }
}
