namespace Main.Domain.Listings;

/// <summary>
/// One row of the creation ledger (FEAT-028, ADR-0039): which author created which listing and when. The daily create cap counts these rows instead of the
/// <c>Listings</c> table, so deleting a listing for good cannot be used to create more than the cap allows. It has no link to the listing (the row must
/// outlive it) and is pruned after 48 hours.
/// </summary>
public sealed class ListingCreation
{
    // For EF Core.
    private ListingCreation()
    {
    }

    private ListingCreation(Guid listingId, Guid authorId, DateTimeOffset createdAt)
    {
        ListingId = listingId;
        AuthorId = authorId;
        CreatedAt = createdAt;
    }

    public Guid ListingId { get; private set; }

    public Guid AuthorId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Records that <paramref name="authorId"/> created <paramref name="listingId"/> at <paramref name="createdAt"/>.</summary>
    public static ListingCreation Record(Guid listingId, Guid authorId, DateTimeOffset createdAt) => new(listingId, authorId, createdAt);
}
