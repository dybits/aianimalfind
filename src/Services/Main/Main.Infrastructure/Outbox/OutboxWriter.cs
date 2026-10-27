using System.Text.Json;
using AIAnimalFind.Contracts.Listings;
using AIAnimalFind.Contracts.Photos;
using Main.Application.Abstractions;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Main.Infrastructure.Storage;

namespace Main.Infrastructure.Outbox;

/// <summary>
/// Adds the integration events of a change to the current context, so they are saved by the same <c>SaveChanges</c> and the same
/// transaction as the change itself (BR-12). It writes rows only; nothing dispatches them in this feature.
/// </summary>
internal sealed class OutboxWriter(MainDbContext db) : IOutbox
{
    internal const string PhotoUploadedType = nameof(PhotoUploadedV1);
    internal const string ListingErasedType = nameof(ListingErasedV1);

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public void AddPhotoUploaded(Listing listing, ListingPhoto photo, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(photo);

        // The message id is a version 7 GUID on purpose: consumers de-duplicate by it. It is not a key (ADR-0003); the row key is sequential.
        var message = ToContract(listing, photo, Guid.CreateVersion7(occurredAt), occurredAt);

        db.OutboxMessages.Add(new OutboxMessage(message.MessageId, PhotoUploadedType, JsonSerializer.Serialize(message, _json), occurredAt));
    }

    public void AddListingErased(Guid listingId, DateTimeOffset occurredAt)
    {
        // Carries the listing id only (FEAT-010): no author, location or text.
        var message = new ListingErasedV1(Guid.CreateVersion7(occurredAt), occurredAt, listingId);

        db.OutboxMessages.Add(new OutboxMessage(message.MessageId, ListingErasedType, JsonSerializer.Serialize(message, _json), occurredAt));
    }

    /// <summary>The event of a stored photo. Carries the exact point (matching needs it) and nothing personal.</summary>
    internal static PhotoUploadedV1 ToContract(Listing listing, ListingPhoto photo, Guid messageId, DateTimeOffset occurredAt) =>
        new(
            messageId,
            occurredAt,
            listing.Id,
            photo.Id,
            BlobNames.Full(listing.Id, photo.Id),
            listing.Type.ToString(),
            listing.Species.ToString(),
            new GeoPointV1(listing.Location.Latitude, listing.Location.Longitude),
            listing.OccurredOn,
            new ListingTraitsV1(listing.Size?.ToString(), listing.Colour, listing.Breed, listing.Collar.ToString(), HasChip: listing.ChipNumber is not null));
}
