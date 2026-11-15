using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Chain;
using AiAnalysis.Application.Guards;
using AiAnalysis.Application.Observability;
using AiAnalysis.Application.Reconcile;
using Microsoft.Extensions.Logging;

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
    IAiRepository repository,
    ReconcileListingHandler reconcile,
    AnalysisChainRunner runner,
    AiAvailability availability,
    TimeProvider time,
    ILogger<DailyMaintenanceHandler> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();

        var due = await marker.GetNextDueAsync(cancellationToken);
        var letters = await deadLetters.ListAsync(cancellationToken);
        var markerDue = due is { } at && at <= now;

        if (!markerDue && letters.Count == 0)
        {
            AiLog.MaintenanceIdle(logger, due is null ? "no marker and no dead letters" : "the marker is in the future");
            return;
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

        AiLog.MaintenanceDone(logger, purged, resumed, replayed);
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
