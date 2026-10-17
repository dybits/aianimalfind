namespace AIAnimalFind.Contracts.Photos;

/// <summary>
/// A photo of a listing was stored. Written by Main to its outbox in the same transaction as the photo (BR-12); the AI analysis
/// service consumes it later (queue <c>ai-requests</c>, ADR-0002). Nothing consumes it yet.
/// <para>
/// The event carries the exact location, because matching needs it; it is meant for the private queue and the AI database only and
/// must never be shown to the public. It carries no author id, email, phone number, chip number or description.
/// </para>
/// </summary>
/// <param name="MessageId">The id consumers use to de-duplicate (a version 7 GUID).</param>
/// <param name="OccurredAt">When the photo was stored (UTC).</param>
/// <param name="ListingId">The listing the photo belongs to.</param>
/// <param name="PhotoId">The photo.</param>
/// <param name="BlobName">The blob name of the full-size JPEG in the private <c>photos</c> container.</param>
/// <param name="ListingType"><c>Lost</c> or <c>Found</c>.</param>
/// <param name="Species"><c>Dog</c>, <c>Cat</c>, <c>Bird</c> or <c>Other</c>.</param>
/// <param name="Location">The exact point.</param>
/// <param name="OccurredOn">The day the pet was lost or found.</param>
/// <param name="Traits">What the author said about the animal.</param>
public sealed record PhotoUploadedV1(
    Guid MessageId,
    DateTimeOffset OccurredAt,
    Guid ListingId,
    Guid PhotoId,
    string BlobName,
    string ListingType,
    string Species,
    GeoPointV1 Location,
    DateOnly OccurredOn,
    ListingTraitsV1 Traits);
