namespace Main.Domain.Listings;

/// <summary>
/// The pure retention rules of a closed listing (FEAT-028, ADR-0039). The three durations are the business promise written on <c>/privacy</c>, so they are
/// domain constants and not configuration.
/// </summary>
public static class ListingRetention
{
    /// <summary>A closed listing is deleted this many calendar months after it was closed (US-2).</summary>
    public const int Months = 6;

    /// <summary>The warning e-mail goes out this long before the deletion, and a mailed listing is never deleted earlier than this after the mail.</summary>
    public static readonly TimeSpan WarningLead = TimeSpan.FromDays(7);

    /// <summary>A listing a moderator restores as Closed is never deleted earlier than this after the restore.</summary>
    public static readonly TimeSpan RestoreFloor = TimeSpan.FromDays(7);

    /// <summary>The deletion date of a listing closed at <paramref name="closedAt"/>: six calendar months later on the UTC instant (the month end is clamped).</summary>
    public static DateTimeOffset DueDateFor(DateTimeOffset closedAt) => closedAt.ToUniversalTime().AddMonths(Months);

    /// <summary>True when the warning mail should be queued: the listing is Closed, not deleted, not warned yet and its date is at most <see cref="WarningLead"/> away.</summary>
    public static bool IsInWarningWindow(Listing listing, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(listing);
        return listing.Status == ListingStatus.Closed
            && !listing.IsDeleted
            && listing.RetentionDueAt is { } due
            && listing.RetentionNoticeAt is null
            && due - now <= WarningLead;
    }

    /// <summary>
    /// True when the retention job may delete the listing now: Closed, not deleted, the date is reached and either the warning was sent (or failed for good)
    /// or the author cannot be mailed (<paramref name="authorMailable"/> false).
    /// </summary>
    public static bool IsDeletable(Listing listing, DateTimeOffset now, bool authorMailable)
    {
        ArgumentNullException.ThrowIfNull(listing);
        return listing.Status == ListingStatus.Closed
            && !listing.IsDeleted
            && listing.RetentionDueAt is { } due
            && due <= now
            && (listing.RetentionNoticeAt is not null || !authorMailable);
    }
}
