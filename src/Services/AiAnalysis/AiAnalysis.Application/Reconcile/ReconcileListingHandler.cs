using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Chain;
using AiAnalysis.Application.Observability;
using AiAnalysis.Application.Projection;
using AiAnalysis.Domain;
using AIAnimalFind.Contracts.Ai;
using Microsoft.Extensions.Logging;

namespace AiAnalysis.Application.Reconcile;

/// <summary>
/// Handles one trigger (02-architecture 7.1): reads the <b>current</b> listing state document (never trusts the event), validates it, and
/// brings the AI data in line - purge for a tombstone, hide and schedule the purge for a Closed or Removed listing, and for an Active
/// listing store the state, diff the photos and run the chain. Duplicates and out-of-order triggers are harmless: a document that is not
/// newer than the stored version only finishes what an earlier delivery left undone (a chain that failed, hide steps that failed), and an
/// invalid document is logged and ignored (success, so the trigger does not retry bad data). Every step is safe to repeat.
/// </summary>
public sealed class ReconcileListingHandler(
    IListingStateReader reader,
    IAiRepository repository,
    IUnitOfWork unitOfWork,
    IAiResultsWriter results,
    IMaintenanceMarker marker,
    AnalysisChainRunner runner,
    IMatchRepository matches,
    ResultProjector projector,
    ListingEraser eraser,
    ErasureGuard erasureGuard,
    ILogger<ReconcileListingHandler> logger)
{
    public async Task HandleAsync(string blobName, CancellationToken cancellationToken)
    {
        if (!StateDocumentRules.IsStateBlobName(blobName))
        {
            AiLog.StateIgnored(logger, "the blob name is not a listing state document name");
            return;
        }

        var read = await reader.ReadAsync(blobName, cancellationToken);
        if (read.Status != StateReadStatus.Read || read.Document is null)
        {
            AiLog.StateIgnored(logger, read.Status == StateReadStatus.NotFound ? "the document does not exist (any more)" : "the document is unreadable or too large");
            return;
        }

        var document = read.Document;
        var problem = StateDocumentRules.Validate(document, blobName);
        if (problem is not null)
        {
            AiLog.StateIgnored(logger, problem);
            return;
        }

        // An account erasure (ADR-0038, version ErasedVersion) or the purge of one listing that Main deleted for good (ADR-0039, version PurgedVersion): final,
        // newer than anything, so it is decided before the version comparison. The purge comes first, the tombstone blob is deleted last; any failure throws and leaves
        // the tombstone for the retry or the daily sweep. Only the account erasure removes the author's call counters: deleting a listing must not reset the AI call limit.
        if (document.Status == ListingStateV1.DeletedStatus && document.Version >= ListingStateV1.PurgedVersion)
        {
            var accountErasure = document.Version == ListingStateV1.ErasedVersion;
            await eraser.EraseAsync(document.ListingId, blobName, read.ETag, removeTombstone: true, [], cancellationToken, eraseAuthorCalls: accountErasure);
            return;
        }

        // Nothing is pending in this scope yet; read the row as it is now (a daily run handles many listings with one repository).
        repository.ResetTracking();
        var listing = await repository.GetListingAsync(document.ListingId, cancellationToken);
        if (listing is not null && document.Version <= listing.SourceVersion)
        {
            await FinishEarlierDeliveryAsync(listing, document, cancellationToken);
            return;
        }

        if (document.Status == ListingStateV1.DeletedStatus)
        {
            await PurgeAsync(document.ListingId, "deleted", cancellationToken);
            return;
        }

        await StoreAsync(document, listing, cancellationToken);

        if (document.Status == nameof(AiListingStatus.Active))
        {
            await repository.RequestVersionAsync(document.ListingId, document.Version, cancellationToken);
            await runner.RunAsync(document.ListingId, cancellationToken);
        }
        else
        {
            // The Active run guards itself at its end; a Closed or Removed document stored after an erasure would otherwise leave a row behind.
            await erasureGuard.EnsureNotErasedAsync(document.ListingId, [], cancellationToken);
        }
    }

    // The stored state is already as new as the document, so nothing is stored again. But the delivery that stored it may have failed afterwards
    // (the model or the embedding was down, a blob delete failed): the platform retries the trigger and this delivery takes over.
    private async Task FinishEarlierDeliveryAsync(AiListing listing, ListingStateV1 document, CancellationToken cancellationToken)
    {
        if (listing.Status != AiListingStatus.Active)
        {
            // The hide steps are idempotent: deleting the result documents again and setting the same marker time is harmless.
            await HideAsync(listing, cancellationToken);
            AiLog.StateNotNewer(logger, document.ListingId, document.Version, listing.SourceVersion);
            return;
        }

        if (!await repository.HasUnfinishedWorkAsync(listing.ListingId, listing.SourceVersion, cancellationToken))
        {
            AiLog.StateNotNewer(logger, document.ListingId, document.Version, listing.SourceVersion);
            return;
        }

        await repository.RequestVersionAsync(listing.ListingId, listing.SourceVersion, cancellationToken);
        await runner.RunAsync(listing.ListingId, cancellationToken);
    }

    private async Task HideAsync(AiListing listing, CancellationToken cancellationToken)
    {
        // Hidden at once for everyone else: its pairs go (the others stop suggesting it), its own result document goes, and the documents of the
        // counterparts that listed it are rewritten. The analysis data is kept for 30 days in case the listing comes back (a new cycle matches it again).
        var counterparts = await matches.DeletePairsOfAsync(listing.ListingId, cancellationToken);
        await results.DeleteResultsAsync(listing.ListingId, cancellationToken);
        await projector.WriteCounterpartsAsync(counterparts, cancellationToken);
        await marker.SetNextDueAsync(listing.PurgeAfter!.Value, cancellationToken);
        AiLog.ListingHidden(logger, listing.ListingId, listing.Status, listing.PurgeAfter.Value);
    }

    /// <summary>Deletes every AI row of the listing and its result documents.</summary>
    public Task PurgeAsync(Guid listingId, string reason, CancellationToken cancellationToken) =>
        eraser.PurgeAsync(listingId, reason, cancellationToken);

    private async Task StoreAsync(ListingStateV1 document, AiListing? existing, CancellationToken cancellationToken)
    {
        var listing = existing;
        if (listing is null)
        {
            listing = AiListing.Create(document.ListingId);
            repository.AddListing(listing);
        }

        var status = Enum.Parse<AiListingStatus>(document.Status);
        var authorRef = Convert.FromHexString(document.AuthorRef!);
        listing.ApplyState(
            document.Version,
            status,
            document.StatusSince!.Value,
            Enum.Parse<ListingKind>(document.ListingType!),
            Enum.Parse<SpeciesKind>(document.Species!),
            document.OccurredOn!.Value,
            new GeoPoint(document.PublicLocation!.Latitude, document.PublicLocation.Longitude),
            authorRef);

        // The cleaned author text (ADR-0026): replaced by every document, so a Closed or Removed document, or one without text, clears it at once.
        // The context row stays until the purge, so a reopen with the same text costs no model call.
        listing.ApplyAuthorText(StateDocumentRules.AuthorTextOf(document));
        listing.SetAnalysisHold(StateDocumentRules.AnalysisHoldOf(document));
        var sync = listing.SyncPhotos([.. document.Photos!.Select(photo => (photo.PhotoId, photo.Position))]);
        if (sync.Changed)
        {
            // A changed photo set gives a Failed or Deferred photo a fresh start; otherwise it would cut the chain for good (02-architecture 7.3).
            foreach (var photo in listing.Photos)
            {
                photo.ResetFailures();
            }
        }

        listing.EnsureWork();

        await unitOfWork.SaveChangesAsync(cancellationToken);

        if (status != AiListingStatus.Active)
        {
            await HideAsync(listing, cancellationToken);
        }
    }
}
