using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Observability;
using AiAnalysis.Application.Projection;
using Microsoft.Extensions.Logging;

namespace AiAnalysis.Application.Reconcile;

/// <summary>
/// Removes what the AI service holds about a listing. <see cref="PurgeAsync"/> is the ordinary purge (a tombstone, an ended retention);
/// <see cref="EraseAsync"/> is the account erasure of ADR-0038: the same purge, plus the author's call counters, <b>every</b> counterpart document
/// rewritten (no cap) and the erasure tombstone blob removed last. The same path serves the purge tombstone of a listing Main deleted for good (ADR-0039):
/// with <c>eraseAuthorCalls</c> <see langword="false"/> the author's call counters stay, so deleting listings can never reset the per-author AI call limit. The order is load-bearing: any failure throws before the tombstone is deleted,
/// so "tombstone present" always means "erasure not finished" and the trigger retry or the daily sweep finishes it. Every step is safe to repeat.
/// </summary>
public sealed class ListingEraser(
    IAiRepository repository,
    IMatchRepository matches,
    IAiResultsWriter results,
    ResultProjector projector,
    IListingStateRemover remover,
    AiMetrics metrics,
    ILogger<ListingEraser> logger)
{
    /// <summary>Deletes every AI row of the listing and its result documents; the counterparts' documents are rewritten (capped, as always).</summary>
    public async Task PurgeAsync(Guid listingId, string reason, CancellationToken cancellationToken)
    {
        // The pairs first (they point at the listing), then the rows, then the documents; the counterparts of the deleted pairs are rewritten last.
        var counterparts = await matches.DeletePairsOfAsync(listingId, cancellationToken);
        await repository.DeleteListingAsync(listingId, cancellationToken);
        await results.DeleteResultsAsync(listingId, cancellationToken);
        await projector.WriteCounterpartsAsync(counterparts, cancellationToken);
        AiLog.ListingPurged(logger, listingId, reason);
    }

    /// <summary>
    /// The account erasure of one listing (ADR-0038). <paramref name="removeTombstone"/> deletes the tombstone blob <paramref name="blobName"/> at the end
    /// (with <paramref name="etag"/> as <c>If-Match</c>); the late-result guard of a run that finds the blob already gone passes <see langword="false"/>.
    /// <paramref name="extraCounterparts"/> are listings whose documents this run just wrote and that must be rewritten as well.
    /// <paramref name="eraseAuthorCalls"/> is <see langword="true"/> for an account erasure and <see langword="false"/> for the purge of one listing (ADR-0039): the author's
    /// counters then stay untouched. A row that is already gone (the soft delete purged it) is fine.
    /// </summary>
    public async Task EraseAsync(
        Guid listingId,
        string blobName,
        string? etag,
        bool removeTombstone,
        IReadOnlyCollection<Guid> extraCounterparts,
        CancellationToken cancellationToken,
        bool eraseAuthorCalls = true)
    {
        ArgumentNullException.ThrowIfNull(extraCounterparts);

        try
        {
            // Nothing is pending here; read the row as it is now. Its author reference is the only link to the author's call counters (BR-6).
            repository.ResetTracking();
            var row = await repository.GetListingAsync(listingId, cancellationToken);
            var authorRef = row?.AuthorRef;

            // Retry-safe order: everything that is only rediscoverable from the row or the pairs (the author reference, the counterparts) is used
            // before the row and the pairs are deleted, and they go last. A failure anywhere leaves the tombstone, the row and the pairs, so the next
            // delivery finds the same work again.
            var authorCalls = eraseAuthorCalls && authorRef is { Length: > 0 } ? await repository.DeleteAuthorCallsAsync(authorRef, cancellationToken) : 0;
            await results.DeleteResultsAsync(listingId, cancellationToken);

            var first = (await matches.GetPairsOfAsync(listingId, cancellationToken)).Select(pair => pair.CounterpartOf(listingId)).ToList();
            var pairs = first.Count;
            var rewrite = first.Concat(extraCounterparts).Where(id => id != listingId).Distinct().ToList();
            await projector.WriteCounterpartsUncappedAsync(rewrite, cancellationToken, excluding: listingId);

            // A pair a parallel matching run added meanwhile: rewrite its counterpart as well (the pairs are still there).
            var late = (await matches.GetPairsOfAsync(listingId, cancellationToken)).Select(pair => pair.CounterpartOf(listingId)).Where(id => !rewrite.Contains(id)).Distinct().ToList();
            await projector.WriteCounterpartsUncappedAsync(late, cancellationToken, excluding: listingId);
            rewrite.AddRange(late);

            // Last: the pairs of both sides and the row (cascades).
            await matches.DeletePairsOfAsync(listingId, cancellationToken);
            await repository.DeleteListingAsync(listingId, cancellationToken);

            metrics.ErasurePurged(eraseAuthorCalls ? "account" : "listing");
            AiLog.ListingErased(logger, listingId, pairs, rewrite.Count, authorCalls);

            if (removeTombstone)
            {
                await RemoveTombstoneAsync(listingId, blobName, etag, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            metrics.ErasureFailed("exception");
            AiLog.ErasureFailed(logger, listingId, exception.GetType().Name);
            throw;
        }
    }

    private async Task RemoveTombstoneAsync(Guid listingId, string blobName, string? etag, CancellationToken cancellationToken)
    {
        var result = await remover.DeleteIfUnchangedAsync(blobName, etag, cancellationToken);
        if (result == StateDeleteResult.Forbidden)
        {
            // The role of INFRA-018 is not applied (yet): the data is purged, the id-only tombstone stays and the daily sweep looks at it again.
            // Do not throw: a retry loop cannot fix a missing role, and the purge is already done.
            metrics.ErasureFailed("forbidden");
            AiLog.ErasureTombstoneNotRemoved(logger, listingId);
        }
    }
}
