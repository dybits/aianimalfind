namespace Main.Domain.Matching;

/// <summary>
/// The author of <see cref="ListingId"/> said "this is my pet" / "this is the pet I found" about a counterpart (FEAT-029, ADR-0040). One row per side
/// and pair, kept with the first confirmation time even when a later request is sent again. It never affects the counterpart's author and holds no person id
/// (the person is the author of the listing).
/// </summary>
public sealed class MatchConfirmation
{
    // For EF Core.
    private MatchConfirmation()
    {
    }

    /// <summary>The confirming author's own listing.</summary>
    public Guid ListingId { get; private set; }

    /// <summary>The confirmed listing. No foreign key: the counterpart may be deleted later and the row is harmless then.</summary>
    public Guid CounterpartListingId { get; private set; }

    /// <summary>The first confirmation, UTC.</summary>
    public DateTimeOffset ConfirmedAt { get; private set; }

    /// <summary>Whether the match was a chip match or an AI suggestion when it was confirmed.</summary>
    public MatchConfirmationKind Kind { get; private set; }

    /// <exception cref="ArgumentException">An id is empty or both ids are equal.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The kind is not defined.</exception>
    public static MatchConfirmation Create(Guid listingId, Guid counterpartListingId, MatchConfirmationKind kind, DateTimeOffset now)
    {
        if (listingId == Guid.Empty || counterpartListingId == Guid.Empty)
        {
            throw new ArgumentException("A match confirmation needs real listing ids.");
        }

        if (listingId == counterpartListingId)
        {
            throw new ArgumentException("A listing cannot confirm itself.", nameof(counterpartListingId));
        }

        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown match kind.");
        }

        return new MatchConfirmation
        {
            ListingId = listingId,
            CounterpartListingId = counterpartListingId,
            Kind = kind,
            ConfirmedAt = now.ToUniversalTime(),
        };
    }
}
