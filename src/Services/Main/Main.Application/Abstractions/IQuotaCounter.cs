namespace Main.Application.Abstractions;

/// <summary>Counts what the per-user caps are measured against (BR-9). Reads the database, so the answer survives restarts.</summary>
public interface IQuotaCounter
{
    /// <summary>
    /// The listings the user created since <paramref name="createdSince"/> (counted from the creation ledger, so deleted ones - even deleted for good -
    /// still count and deleting and re-creating is no way around the daily cap) and the user's Active listings that are not deleted.
    /// </summary>
    Task<ListingQuota> GetAsync(Guid userId, DateTimeOffset createdSince, CancellationToken cancellationToken);
}

/// <summary>The counts behind the caps.</summary>
/// <param name="CreatedInWindow">Listings created inside the window, deleted ones included.</param>
/// <param name="OldestCreatedInWindow">The creation time of the oldest of them; the daily cap frees a slot 24 hours after it.</param>
/// <param name="ActiveCount">Active listings that are not deleted.</param>
public sealed record ListingQuota(int CreatedInWindow, DateTimeOffset? OldestCreatedInWindow, int ActiveCount);
