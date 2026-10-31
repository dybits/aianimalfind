using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>
/// Sends the account-deletion confirmation e-mails stored in <c>auth.DeletionConfirmations</c> (FEAT-012, ADR-0024), the same way the erasure
/// retrier of FEAT-010 and Main's e-mail dispatcher work: one repair and one pass at start-up, then it sleeps until the time the last pass named
/// (the next due row, the end of the send budget, or the next hard stop) or until the completion of an erasure signals new work. With an empty
/// table it waits for the signal only - <b>no timer</b> - so a paused serverless database is not woken for nothing. A pass that fails (the
/// database could not be used) is repeated after the first backoff step; the dispatcher never stops on its own.
/// </summary>
public sealed class DeletionConfirmationDispatcher(
    IServiceScopeFactory scopes,
    DeletionConfirmationSignal signal,
    IOptions<DeletionConfirmationOptions> options,
    TimeProvider time,
    ILogger<DeletionConfirmationDispatcher> logger) : BackgroundService
{
    /// <summary>The shortest wait between two passes, so a row that stays due cannot make the loop spin.</summary>
    internal static readonly TimeSpan MinimumGap = TimeSpan.FromSeconds(1);

    private bool _repaired;

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Do not hold up the start of the host with the first scan.
        await Task.Yield();

        if (!options.Value.Enabled)
        {
            DeletionConfirmationLog.CaptureDisabled(logger);
        }

        // In Development the first pass can run before the start-up migration has created auth.DeletionConfirmations; that read fails, is logged by
        // type and retried after the first backoff step.
        while (!stoppingToken.IsCancellationRequested)
        {
            DateTimeOffset? next;
            try
            {
                next = await RunPassAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // By design: whatever the database or the provider throws, the loop retries after the first backoff step.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                // The database could not be used: try again after the first backoff step. Type only, never the message.
                DeletionConfirmationLog.DataAccessFailed(logger, exception.GetType().Name);
                next = time.GetUtcNow() + options.Value.BackoffAfter(1);
            }

            try
            {
                await WaitAsync(next, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>
    /// One pass in a fresh scope; before the very first pass the start-up repair runs once. Returns when the next pass is due
    /// (<see langword="null"/>: nothing is stored).
    /// </summary>
    internal async Task<DateTimeOffset?> RunPassAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();

        if (!_repaired)
        {
            await scope.ServiceProvider.GetRequiredService<IDeletionConfirmationStore>().RepairCompletedAsync(time.GetUtcNow(), cancellationToken);
            _repaired = true;
        }

        return await scope.ServiceProvider.GetRequiredService<IDeletionConfirmationPass>().RunPassAsync(cancellationToken);
    }

    private async Task WaitAsync(DateTimeOffset? next, CancellationToken cancellationToken)
    {
        if (next is null)
        {
            // Nothing stored: no timer, only the signal of a completed erasure.
            await signal.WaitAsync(cancellationToken);
            return;
        }

        var delay = next.Value - time.GetUtcNow();
        if (delay < MinimumGap)
        {
            delay = MinimumGap;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var signalled = signal.WaitAsync(linked.Token);
        var elapsed = Task.Delay(delay, time, linked.Token);
        await Task.WhenAny(signalled, elapsed);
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
    }
}
