using Main.Application.Observability;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.Listings.Retention;

/// <summary>One pass of the purge worker (FEAT-028); a port so the worker is unit-testable without a database.</summary>
public interface IListingPurgePass
{
    /// <summary>Runs one pass and returns what it did.</summary>
    Task<PurgePassResult> RunAsync(CancellationToken cancellationToken);
}

/// <summary>What one purge pass did (counts only).</summary>
/// <param name="Purged">Listings deleted for good.</param>
/// <param name="Failed">Listings whose purge failed (they stay in the queue for the next pass).</param>
/// <param name="CutOff"><see langword="true"/> when the pass stopped early (the time budget or the cap) and more may wait.</param>
/// <param name="LedgerPruned">Creation-ledger rows deleted.</param>
/// <param name="Duration">How long the pass ran.</param>
public sealed record PurgePassResult(int Purged, int Failed, bool CutOff, int LedgerPruned, TimeSpan Duration);

/// <summary>
/// One purge pass (FEAT-028, ADR-0039): takes the soft-deleted listings, oldest first, and purges each in its own transaction through <see cref="IListingPurgeStore"/>. A failure of one
/// listing is logged by id, counted and never stops the others; a second run finds nothing left to do. The pass stops before the next listing when the cap or the time budget is
/// reached (the rest waits for the next pass or signal). It also prunes the creation ledger. In this release the pass purges only: the retention phases (warning mail, automatic
/// deletion of closed listings) are not part of it.
/// </summary>
public sealed class ListingPurgePass(
    IListingPurgeStore store,
    IOptions<RetentionOptions> options,
    TimeProvider time,
    MainMetrics metrics,
    ILogger<ListingPurgePass> logger) : IListingPurgePass
{
    /// <summary>A purge that waited longer than this is labelled <c>legacy</c> in the log and the metric (rows deleted before this feature existed, or a long outage); it is only a label.</summary>
    internal static readonly TimeSpan LegacyAge = TimeSpan.FromDays(7);

    public async Task<PurgePassResult> RunAsync(CancellationToken cancellationToken)
    {
        var limits = options.Value;
        var startedAt = time.GetTimestamp();
        var purged = 0;
        var failed = 0;
        var cutOff = false;

        var queue = await store.GetQueueAsync(limits.MaxPurgesPerPass, cancellationToken);
        foreach (var candidate in queue)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (time.GetElapsedTime(startedAt) >= limits.MaxPassDuration)
            {
                cutOff = true;
                MainLog.PurgePassCutOff(logger, limits.MaxPassDuration.TotalSeconds);
                break;
            }

            try
            {
                var now = time.GetUtcNow();
                var result = await store.PurgeAsync(candidate.ListingId, now, cancellationToken);
                if (result.Outcome == PurgeOutcome.Purged)
                {
                    purged++;
                    var reason = now - candidate.DeletedAt > LegacyAge ? DeletionReason.Legacy : DeletionReason.Author;
                    metrics.ListingPurged(reason);
                    MainLog.ListingPurged(logger, candidate.ListingId, reason);
                }

                if (result.OrphanReportsScrubbed > 0)
                {
                    MainLog.OrphanReportsScrubbed(logger, result.OrphanReportsScrubbed);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failed++;
                metrics.ListingPurgeFailed();
                MainLog.ListingPurgeFailed(logger, candidate.ListingId, exception.GetType().Name);
            }
        }

        cutOff |= queue.Count >= limits.MaxPurgesPerPass;

        var pruned = await PruneLedgerAsync(limits, cancellationToken);
        await RefreshGaugesAsync(cancellationToken);

        var elapsed = time.GetElapsedTime(startedAt);
        MainLog.PurgePassDone(logger, purged, failed, (long)elapsed.TotalMilliseconds);
        return new PurgePassResult(purged, failed, cutOff, pruned, elapsed);
    }

    private async Task<int> PruneLedgerAsync(RetentionOptions limits, CancellationToken cancellationToken)
    {
        try
        {
            var pruned = await store.PruneCreationLedgerAsync(time.GetUtcNow() - limits.CreationLedgerKeep, cancellationToken);
            if (pruned > 0)
            {
                MainLog.CreationLedgerPruned(logger, pruned);
            }

            return pruned;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return 0;
        }
    }

    private async Task RefreshGaugesAsync(CancellationToken cancellationToken)
    {
        try
        {
            var backlog = await store.GetBacklogAsync(cancellationToken);
            metrics.SetPurgeBacklog(backlog.Pending, backlog.OldestDeletedAt is { } oldest ? time.GetUtcNow() - oldest : TimeSpan.Zero);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
        }
    }
}
