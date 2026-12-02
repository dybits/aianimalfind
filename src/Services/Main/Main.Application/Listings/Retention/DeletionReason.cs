namespace Main.Application.Listings.Retention;

/// <summary>Why a listing was deleted for good, as a label for logs and metrics (FEAT-028). It is not stored: the purge classifies by how long the row waited.</summary>
public enum DeletionReason
{
    /// <summary>The author deleted the listing and the purge ran in time.</summary>
    Author,

    /// <summary>The row had waited longer than a week (deleted before FEAT-028 existed, or a long outage).</summary>
    Legacy,
}
