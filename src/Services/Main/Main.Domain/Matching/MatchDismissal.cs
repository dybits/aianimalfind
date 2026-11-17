namespace Main.Domain.Matching;

/// <summary>The author of <see cref="ListingId"/> hid a counterpart from their own list ("Not the same animal"). It never affects the counterpart's author.</summary>
public sealed class MatchDismissal
{
    // For EF Core.
    private MatchDismissal()
    {
    }

    public Guid ListingId { get; private set; }

    /// <summary>The dismissed listing. No foreign key: the counterpart may be deleted later and the row is harmless then.</summary>
    public Guid CounterpartListingId { get; private set; }

    public DateTimeOffset DismissedAt { get; private set; }

    public static MatchDismissal Create(Guid listingId, Guid counterpartListingId, DateTimeOffset now) =>
        new() { ListingId = listingId, CounterpartListingId = counterpartListingId, DismissedAt = now };
}
