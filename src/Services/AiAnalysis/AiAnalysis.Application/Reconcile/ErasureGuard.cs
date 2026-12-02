using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Observability;
using Microsoft.Extensions.Logging;

namespace AiAnalysis.Application.Reconcile;

/// <summary>
/// The late-result guard (ADR-0038, R1): an analysis or a reconcile that started before the account was erased may write rows, a result document
/// or counterpart entries after the purge. At the end of every such run one properties request on the state blob tells whether the listing was
/// erased meanwhile (the blob is an erasure or purge tombstone, or already deleted by a finished erasure or purge); then everything is purged again, including the
/// counterparts this run touched. <b>State blobs in <c>listing-state</c> must never be deleted by hand:</b> a missing blob is taken as proof of an
/// erasure, so the next run of that listing would purge its live AI data (logged at Error). A failing request is not caught: the trigger is retried and every step is idempotent.
/// </summary>
public sealed class ErasureGuard(IListingStateReader reader, ListingEraser eraser, AiMetrics metrics, ILogger<ErasureGuard> logger)
{
    public async Task EnsureNotErasedAsync(Guid listingId, IReadOnlyCollection<Guid> touchedCounterparts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(touchedCounterparts);

        var blobName = listingId.ToString("N") + ".json";
        var state = await reader.GetStateAsync(blobName, cancellationToken);
        if (state == StateExistence.Present)
        {
            return;
        }

        metrics.LateResultPurged();
        AiLog.LateResultPurged(logger, listingId, state);

        // Missing: the erasure or purge already finished, so there is no blob to delete (it cannot be told which; the author's counters are removed, as an account
        // erasure needs - a late run in the narrow window after a listing purge may therefore reset them once). Erased: the account erasure is still open; finish it,
        // tombstone included. Purged: the listing purge is still open; finish it with the author's counters kept (ADR-0039).
        await eraser.EraseAsync(
            listingId,
            blobName,
            etag: null,
            removeTombstone: state is StateExistence.Erased or StateExistence.Purged,
            touchedCounterparts,
            cancellationToken,
            eraseAuthorCalls: state != StateExistence.Purged);
    }
}
