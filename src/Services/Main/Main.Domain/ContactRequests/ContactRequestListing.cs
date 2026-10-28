namespace Main.Domain.ContactRequests;

/// <summary>
/// One of the requester's own listings attached to a contact request (BR-14), shown to the author as a card. The row lives and dies with
/// its request (an owner-deleted listing keeps its row and is shown as "No longer available", BR-17).
/// </summary>
public sealed class ContactRequestListing
{
    // For EF Core.
    private ContactRequestListing()
    {
    }

    internal ContactRequestListing(Guid contactRequestId, Guid listingId, byte position)
    {
        ContactRequestId = contactRequestId;
        ListingId = listingId;
        Position = position;
    }

    public Guid ContactRequestId { get; private set; }

    public Guid ListingId { get; private set; }

    /// <summary>The order the requester chose, 0 to 2.</summary>
    public byte Position { get; private set; }
}
