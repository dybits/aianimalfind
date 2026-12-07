using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Chain;
using AiAnalysis.Application.Guards;
using AiAnalysis.Application.Observability;
using AiAnalysis.Application.Reconcile;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AiAnalysis.Application.Maintenance;

/// <summary>
/// The daily run (00:15 UTC, 02-architecture 7.5). It reads the marker blob and lists the Event Grid dead letters first; when neither has
/// due work it returns <b>without opening the database</b>, so an idle service never wakes the serverless database (no scheduler against it).
/// Otherwise it replays dead-lettered documents, purges listings whose retention ended (also while the AI is switched off or the key is not
/// set - retention does not depend on the model) and resumes pending, deferred or failed photos and runs that a crashed owner left unfinished,
/// oldest first, under the same guards (only while the AI is on); finally it writes the next due time (or removes the marker).
/// </summary>
public sealed class DailyMaintenanceHandler(
    IMaintenanceMarker marker,
    IDeadLetterReader deadLetters,
    IErasureTombstoneLister tombstones,
    IAiRepository repository,
    ReconcileListingHandler reconcile,
    AnalysisChainRunner runner,
    AiAvailability availability,
    AiMetrics metrics,
    TimeProvider time,
    ILogger<DailyMaintenanceHandler> logger,
    IOptions<AiOptions>? options = null,
    MatchRescoreSweep? rescore = null)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();

        var due = await marker.GetNextDueAsync(cancellationToken);
        var letters = await deadLetters.ListAsync(cancellationToken);
        var markerDue = due is { } at && at <= now;

        // Storage only, like the two reads above: an erasure tombstone still present means an erasure was not finished (ADR-0038). It is the only thing
        // besides the marker and the dead letters that opens the database.
        var erasures = await tombstones.ListAsync(cancellationToken);
        metrics.TombstonesPending(erasures.BlobNames.Count);
        if (erasures.BlobNames.Count > 0)
        {
            AiLog.ErasureTombstonesPending(logger, erasures.BlobNames.Count);
        }

        // Storage only as well (FEAT-032): the scoring fingerprint against the control blob. A difference is the fourth reason to open the database.
        var rescoreDue = rescore is not null && await rescore.IsDueAsync(cancellationToken);

        if (!markerDue && letters.Count == 0 && erasures.BlobNames.Count == 0 && !rescoreDue)
        {
            AiLog.MaintenanceIdle(logger, due is null ? "no marker, no dead letters and no erasure tombstones" : "the marker is in the future");
            return;
        }

        // Erasures first: personal data goes before routine work. One failing tombstone does not stop the others (it stays and is tried tomorrow).
        var erased = 0;
        var truncated = erasures.Truncated;
        var started = time.GetTimestamp();
        var budget = options?.Value.ErasureSweepBudget ?? new AiOptions().ErasureSweepBudget;
        foreach (var name in erasures.BlobNames)
        {
            // The budget keeps the routine steps below reachable (SEC-F26-04): what is not reached stays and is looked at by the next run.
            if (time.GetElapsedTime(started) >= budget)
            {
                truncated = true;
                break;
            }

            var listingId = Guid.ParseExact(name[..^".json".Length], "N");
            if (await TryAsync(listingId, () => reconcile.HandleAsync(name, cancellationToken)))
            {
                erased++;
            }
        }

        var replayed = 0;
        foreach (var letter in letters)
        {
            var (complete, count) = await ReplayAsync(letter, cancellationToken);
            replayed += count;
            if (complete)
            {
                await deadLetters.DeleteAsync(letter.BlobName, cancellationToken);
            }
        }

        var purged = 0;
        foreach (var listingId in await repository.GetPurgeDueAsync(now, cancellationToken))
        {
            if (await TryAsync(listingId, () => reconcile.PurgeAsync(listingId, "retention ended", cancellationToken)))
            {
                purged++;
            }
        }

        if (truncated)
        {
            AiLog.ErasureTombstonesTruncated(logger);
        }

        metrics.TombstonesPending(erasures.BlobNames.Count - erased);

        var resumed = 0;
        if (availability.IsConfiguredOn)
        {
            foreach (var listingId in await repository.GetResumableAsync(now, cancellationToken))
            {
                if (await TryAsync(listingId, () => runner.RunAsync(listingId, cancellationToken)))
                {
                    resumed++;
                }
            }
        }

        if (rescoreDue)
        {
            // After the resumed work, so the lease-based chain runs finish first; works while the AI is switched off (no language-model call is made).
            await rescore!.RunAsync(cancellationToken);
        }

        var next = await repository.GetNextDueAsync(cancellationToken);
        if (next is { } nextDue)
        {
            // Keep the marker in step with the database: one conditional write replaces it (SetNextDue would keep the earlier, past time).
            await marker.ReplaceAsync(nextDue, cancellationToken);
        }
        else
        {
            await marker.ClearAsync(cancellationToken);
        }

        AiLog.MaintenanceDone(logger, purged, resumed, replayed, erased);
    }

    private async Task<(bool Complete, int Count)> ReplayAsync(DeadLetter letter, CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var name in letter.StateBlobNames.Distinct(StringComparer.Ordinal))
        {
            try
            {
                await reconcile.HandleAsync(name, cancellationToken);
                count++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The dead letter is kept so the next run tries again.
                AiLog.StateIgnored(logger, "a dead-lettered document could not be replayed (" + exception.GetType().Name + ")");
                return (false, count);
            }
        }

        return (true, count);
    }

    private async Task<bool> TryAsync(Guid listingId, Func<Task> work)
    {
        try
        {
            await work();
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            AiLog.MaintenanceItemFailed(logger, listingId, exception.GetType().Name);
            return false;
        }
    }
}
