using Main.Application.Erasure;
using Main.Application.Observability;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Infrastructure.Erasure;

/// <summary>
/// Finishes the photo-folder deletes of erased accounts that did not succeed right after the commit (FEAT-010, ADR-0021).
/// <para>
/// One scan at start-up, then it waits for the earliest <c>NextAttemptAt</c> or for a signal. With nothing pending it waits for the
/// signal only - no timer - so a paused serverless database is never woken for nothing. A failed folder is retried with the
/// configured backoff (the last step repeats) and is never given up: the story guarantees physical deletion within 30 days, so a row
/// older than <c>WarnAfter</c> is logged as a warning and older than <c>ErrorAfter</c> as an error. Every step is idempotent.
/// </para>
/// </summary>
public sealed class PhotoFolderErasureRetrier(
    IServiceScopeFactory scopes,
    PhotoFolderErasureSignal signal,
    IOptions<ErasureOptions> options,
    TimeProvider time,
    MainMetrics metrics,
    ILogger<PhotoFolderErasureRetrier> logger) : BackgroundService
{
    /// <summary>How many due folders one pass handles; more are picked up by the next pass at once.</summary>
    internal const int BatchSize = 100;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Do not hold up the start of the host with the first scan.
        await Task.Yield();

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
            catch (Exception exception)
            {
                // The database (or Blob) could not be used: try again after the first backoff step. Type only, never the message.
                MainLog.DataAccessFailed(logger, exception.GetType().Name);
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
    /// One pass: tries every due folder, records the failures with their next attempt, refreshes the gauge and the log line, and returns
    /// the earliest next attempt of any pending folder (<see langword="null"/> when nothing is pending).
    /// </summary>
    internal async Task<DateTimeOffset?> RunPassAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;

        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IPhotoFolderErasureStore>();
        var processor = scope.ServiceProvider.GetRequiredService<IPhotoFolderErasureProcessor>();

        var due = await store.GetDueAsync(time.GetUtcNow(), BatchSize, cancellationToken);
        foreach (var folder in due)
        {
            if (await processor.TryEraseAsync(folder.ListingId, cancellationToken))
            {
                continue;
            }

            var nextAttempt = time.GetUtcNow() + settings.BackoffAfter(folder.Attempts + 1);
            await store.RecordFailureAsync(folder.ListingId, nextAttempt, cancellationToken);
        }

        var summary = await store.GetSummaryAsync(cancellationToken);
        metrics.SetPhotoFoldersPending(summary.Count);
        if (summary.Count == 0)
        {
            return null;
        }

        var age = summary.Oldest is { } oldest ? time.GetUtcNow() - oldest : TimeSpan.Zero;
        var level = age >= settings.ErrorAfter ? LogLevel.Error : age >= settings.WarnAfter ? LogLevel.Warning : LogLevel.Information;
        MainLog.PhotoFolderErasurePending(logger, level, summary.Count, (long)age.TotalHours);

        return await store.GetEarliestNextAttemptAsync(cancellationToken);
    }

    private async Task WaitAsync(DateTimeOffset? next, CancellationToken cancellationToken)
    {
        if (next is null)
        {
            // Nothing pending: no timer, only the signal of a new erasure.
            await signal.WaitAsync(cancellationToken);
            return;
        }

        var delay = next.Value - time.GetUtcNow();
        if (delay <= TimeSpan.Zero)
        {
            // A zero or negative delay (a row that is already due) simply runs the next pass at once. That cannot spin: a row whose
            // delete failed always gets a future NextAttemptAt (now + backoff) in RunPassAsync, so it is not due again in the same instant.
            return;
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
