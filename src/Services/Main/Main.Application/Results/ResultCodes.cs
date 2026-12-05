namespace Main.Application.Results;

/// <summary>The stable codes of conflicts, limits and outages (design sections 3.1 and 3.3). The API turns them into problem types.</summary>
public static class ResultCodes
{
    public const string ActiveListingLimit = "active-listing-limit";
    public const string DailyListingLimit = "daily-listing-limit";
    public const string TryAgain = "try-again";
    public const string PhotoStoreUnavailable = "photo-store-unavailable";
    public const string DatabaseUnavailable = "database-unavailable";
    public const string ImageProcessingBusy = "image-processing-busy";

    // Reports and moderation (US-6, US-7).
    public const string OwnListing = "own-listing";
    public const string AlreadyReported = "already-reported";
    public const string ReportLimit = "report-limit";
    public const string NoOpenReports = "no-open-reports";
    public const string RoleCheckUnavailable = "role-check-unavailable";

    // Contact requests (FEAT-011, 02-architecture.md section 3).
    public const string ListingNotContactable = "listing-not-contactable";
    public const string AttachmentNotEligible = "attachment-not-eligible";
    public const string ContactRequestOpen = "contact-request-open";
    public const string ContactCooldown = "contact-cooldown";
    public const string ContactAlreadyShared = "contact-already-shared";
    public const string ContactDailyLimit = "contact-daily-limit";

    /// <summary>The one answer for an unknown contact request and for one the caller is not a party of (404, identical).</summary>
    public const string ContactRequestNotFound = "contact-request-not-found";

    // Account erasure (FEAT-010).

    /// <summary>The account behind the token was deleted: every write is refused with 401.</summary>
    public const string AccountDeleted = "account-deleted";
    // Matches (FEAT-017).
    public const string ListingNotFound = "listing-not-found";
    public const string MatchNotFound = "match-not-found";

    // Match confirmation (FEAT-029, 02-architecture.md section 3).

    /// <summary>The caller hid the counterpart with "Not the same animal": it cannot be confirmed until the dismissal is undone (409).</summary>
    public const string MatchDismissed = "match-dismissed";

    /// <summary>The caller confirmed the pair: "Not the same animal" is refused (409).</summary>
    public const string MatchConfirmed = "match-confirmed";

    /// <summary>The other person already marked the pair as a match and their request is open: answer it instead (409, carries the request id).</summary>
    public const string MatchRequestReceived = "match-request-received";
}
