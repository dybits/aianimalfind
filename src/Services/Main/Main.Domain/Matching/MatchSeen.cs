namespace Main.Domain.Matching;

/// <summary>When the author last looked at the matches of a listing; the "new match" badge counts what is newer.</summary>
public sealed class MatchSeen
{
    // For EF Core.
    private MatchSeen()
    {
    }

    public Guid ListingId { get; private set; }

    public DateTimeOffset SeenAt { get; private set; }

    public static MatchSeen Create(Guid listingId, DateTimeOffset now) => new() { ListingId = listingId, SeenAt = now };
}
