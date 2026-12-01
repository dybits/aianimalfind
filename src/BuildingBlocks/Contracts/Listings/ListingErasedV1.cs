namespace AIAnimalFind.Contracts.Listings;

/// <summary>
/// A listing was erased because its author deleted the account (FEAT-010). Written by Main to its outbox in the same transaction
/// as the hard delete; Main's listing-state dispatcher turns it into an erasure tombstone
/// (<c>ListingStateV1.ErasedVersion</c>, ADR-0038) and the AI analysis side purges everything it holds about the listing.
/// <para>
/// It carries the listing id only: no author, email, location or text.
/// </para>
/// </summary>
/// <param name="MessageId">The id consumers use to de-duplicate (a version 7 GUID).</param>
/// <param name="OccurredAt">When the listing was erased (UTC).</param>
/// <param name="ListingId">The erased listing.</param>
public sealed record ListingErasedV1(
    Guid MessageId,
    DateTimeOffset OccurredAt,
    Guid ListingId);
