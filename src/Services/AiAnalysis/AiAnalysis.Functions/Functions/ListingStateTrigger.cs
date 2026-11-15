using AiAnalysis.Application.Reconcile;
using Azure.Storage.Blobs;
using Microsoft.Azure.Functions.Worker;

namespace AiAnalysis.Functions.Functions;

/// <summary>
/// Fires when Main writes or rewrites a listing state document (<c>listing-state/{listingId:N}.json</c>). The trigger is an Event Grid based
/// blob trigger (the only kind Flex Consumption supports) with an identity-based connection <c>StateStorage</c>. It is deliberately thin: the
/// handler reads the <b>current</b> document itself and never trusts the event, so duplicates and out-of-order events are harmless. A failure
/// is retried by the platform (five times, then the poison queue <c>webjobs-blobtrigger-poison</c>).
/// </summary>
public sealed class ListingStateTrigger(ReconcileListingHandler handler)
{
    [Function(nameof(ListingStateTrigger))]
    public Task RunAsync(
        [BlobTrigger("listing-state/{name}", Source = BlobTriggerSource.EventGrid, Connection = "StateStorage")] BlobClient blob,
        string name,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(blob);

        return handler.HandleAsync(name, cancellationToken);
    }
}
