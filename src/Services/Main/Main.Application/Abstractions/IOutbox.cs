namespace Main.Application.Abstractions;

/// <summary>
/// The transactional outbox: records the integration events of a change in the same transaction as the change itself (BR-12).
/// The listing state dispatcher (ADR-0016) delivers the records to the AI service after the commit.
/// </summary>
public interface IOutbox
{
    /// <summary>
    /// Adds one <c>ListingStateChangedV1</c> record for the listing; written with the next <see cref="IUnitOfWork.SaveChangesAsync"/>.
    /// The record carries only the listing id: the dispatcher builds the state document from the listing's current row.
    /// </summary>
    void AddListingStateChanged(Guid listingId, DateTimeOffset occurredAt);

    /// <summary>Adds one <c>ListingErasedV1</c> record (FEAT-010: the listing was erased with its author's account); carries the listing id only.</summary>
    void AddListingErased(Guid listingId, DateTimeOffset occurredAt);
}
