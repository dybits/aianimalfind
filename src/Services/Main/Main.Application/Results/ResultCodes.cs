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

    // Matches (FEAT-017).
    public const string ListingNotFound = "listing-not-found";
    public const string MatchNotFound = "match-not-found";
}
