using Main.Domain.Listings;

namespace Main.Application.Abstractions;

/// <summary>
/// The transactional outbox: records the integration events of a change in the same transaction as the change itself (BR-12).
/// Nothing consumes the records in this feature; a later dispatcher delivers them to the AI service.
/// </summary>
public interface IOutbox
{
    /// <summary>Adds one <c>PhotoUploadedV1</c> record for the photo; written with the next <see cref="IUnitOfWork.SaveChangesAsync"/>.</summary>
    void AddPhotoUploaded(Listing listing, ListingPhoto photo, DateTimeOffset occurredAt);

    /// <summary>Adds one <c>ListingErasedV1</c> record (FEAT-010: the listing was erased with its author's account); carries the listing id only.</summary>
    void AddListingErased(Guid listingId, DateTimeOffset occurredAt);
}
