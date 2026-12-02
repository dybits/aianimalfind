namespace Main.Application.Email;

/// <summary>One listing named in a retention warning e-mail.</summary>
/// <param name="Id">The listing id (the link of a single-listing mail).</param>
/// <param name="Title">The generated listing title (type, species and the last segment of the author's own area text), like in every other mail.</param>
/// <param name="DeleteOn">The day the listing is deleted at the earliest (UTC date): the later of its date and seven days from now, which is what the stamp after the send sets.</param>
public sealed record RetentionMailListing(Guid Id, string Title, DateOnly DeleteOn);

/// <summary>
/// What a retention warning says, read at send time (FEAT-028): the author's Closed listings in the seven-day window (at most 20 titled, the rest counted), whether the author's address is
/// still verified, and the ids of <b>every</b> listing the mail covers (they are stamped after the send). By construction there is no member for coordinates, a chip number or a phone number.
/// </summary>
/// <param name="Listings">The first listings, soonest date first, at most 20.</param>
/// <param name="More">How many further listings the mail covers without naming them.</param>
/// <param name="AllListingIds">Every listing the mail covers (the named ones and the rest).</param>
/// <param name="Verified">Whether the author's address is verified (Main's snapshot) and the author is not erased.</param>
public sealed record RetentionMailContext(IReadOnlyList<RetentionMailListing> Listings, int More, IReadOnlyList<Guid> AllListingIds, bool Verified)
{
    /// <summary>How many listings the mail names at most.</summary>
    public const int MaxNamed = 20;

    /// <summary>How many listings the mail covers in all.</summary>
    public int Total => Listings.Count + More;
}

/// <summary>Finds what a retention warning e-mail needs at send time (FEAT-028).</summary>
public interface IRetentionMailContextLookup
{
    /// <summary>
    /// The author's Closed, not deleted, not yet warned listings whose date is at most seven days away at <paramref name="now"/>; <see langword="null"/> when there is none (the mail is dropped
    /// as <c>listing-ended</c>: everything was reopened, deleted or already warned).
    /// </summary>
    Task<RetentionMailContext?> FindAsync(Guid authorId, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>Records what became of a retention warning e-mail on the listings it covered (FEAT-028).</summary>
public interface IRetentionNoticeStore
{
    /// <summary>
    /// The e-mail was handed to the provider: in <b>one transaction</b> stamps <c>RetentionNoticeAt</c> on the listings (their date moves to at least seven days after <paramref name="sentAt"/>) and deletes the
    /// outbox row - but the row only while <paramref name="email"/>'s lease still holds. Returns whether the row was deleted. A crash between the send and this call sends the e-mail again (at-least-once).
    /// </summary>
    Task<bool> CompleteSentAsync(DueEmail email, IReadOnlyList<Guid> listingIds, DateTimeOffset sentAt, CancellationToken cancellationToken);

    /// <summary>
    /// The e-mail can never be sent (the provider refused the address): the author's listings in the window are stamped as warned at <paramref name="failedAt"/> and get a date at least seven days later, so they
    /// are treated like those of an author who cannot be mailed but never deleted earlier than a week after the refusal. Returns how many listings were stamped.
    /// </summary>
    Task<int> MarkFailedAsync(Guid authorId, DateTimeOffset failedAt, CancellationToken cancellationToken);
}
