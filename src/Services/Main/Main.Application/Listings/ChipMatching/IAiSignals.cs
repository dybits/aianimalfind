namespace Main.Application.Listings.ChipMatching;

/// <summary>
/// Moves the "signal version" of a listing so that the next state document is newer than the last one without touching the listing row
/// (no false edit conflict for its author). Written inside the caller's transaction.
/// </summary>
public interface IAiSignals
{
    /// <summary>Creates or updates the signal row of the listing. Idempotent; concurrent calls for the same listing are safe.</summary>
    Task BumpAsync(Guid listingId, DateTimeOffset now, CancellationToken cancellationToken);
}
