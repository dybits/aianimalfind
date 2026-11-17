namespace Main.Domain.Matching;

/// <summary>
/// A bump of a listing's "AI signal" version (FEAT-017, ADR-0027). When a chip match of a listing is lost, Main must publish a newer state
/// document for it without touching the listing row itself (no false edit conflict for its author). The SQL <c>rowversion</c> of this row
/// comes from the same database-wide counter as <c>Listings.Version</c>, so <c>max(listing version, signal version)</c> is monotonic.
/// </summary>
public sealed class ListingAiSignal
{
    // For EF Core.
    private ListingAiSignal()
    {
    }

    public Guid ListingId { get; private set; }

    /// <summary>The SQL <c>rowversion</c>; it moves on every update of the row.</summary>
    public byte[] Version { get; private set; } = [];

    public DateTimeOffset SignalledAt { get; private set; }

    public static ListingAiSignal Create(Guid listingId, DateTimeOffset now) => new() { ListingId = listingId, SignalledAt = now };
}
