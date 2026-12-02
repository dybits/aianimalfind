namespace Main.Application.Listings.Retention;

/// <summary>
/// The data side of the listing purge (FEAT-028, ADR-0039): finds the soft-deleted listings and deletes one of them for good in one transaction. A Main-owned port so the
/// pass is unit-testable without a database.
/// </summary>
public interface IListingPurgeStore
{
    /// <summary>The soft-deleted listings still waiting, oldest deletion first, at most <paramref name="max"/>.</summary>
    Task<IReadOnlyList<PurgeCandidate>> GetQueueAsync(int max, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes one soft-deleted listing and everything that points at it in one transaction (contact requests, match data, outbox rows, photo rows), keeps the report rows
    /// without their comments, never touches the moderation audit rows, and records the photo-folder erasure and the purge tombstone to deliver. The listing row is locked
    /// first and the deletion flag is checked again inside the transaction, so a listing that is not deleted is never purged. Idempotent: an id without a row is done.
    /// </summary>
    Task<ListingPurgeResult> PurgeAsync(Guid listingId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>How many soft-deleted listings wait and since when the oldest does (for the gauges).</summary>
    Task<PurgeBacklog> GetBacklogAsync(CancellationToken cancellationToken);

    /// <summary>Deletes the creation-ledger rows older than <paramref name="olderThan"/>. Returns the number of rows.</summary>
    Task<int> PruneCreationLedgerAsync(DateTimeOffset olderThan, CancellationToken cancellationToken);
}

/// <summary>A soft-deleted listing in the purge queue.</summary>
/// <param name="ListingId">The listing id.</param>
/// <param name="DeletedAt">When it was soft-deleted.</param>
public sealed record PurgeCandidate(Guid ListingId, DateTimeOffset DeletedAt);

/// <summary>How a purge of one listing ended.</summary>
public enum PurgeOutcome
{
    /// <summary>The listing and everything pointing at it was deleted.</summary>
    Purged,

    /// <summary>The listing row was already gone: nothing to do (an earlier or parallel purge finished it).</summary>
    AlreadyGone,

    /// <summary>The row exists but is not deleted (it cannot happen through the API): nothing was changed.</summary>
    NotDeleted,
}

/// <summary>The result of purging one listing.</summary>
/// <param name="Outcome">How it ended.</param>
/// <param name="OrphanReportsScrubbed">How many report rows of listings without a row were scrubbed on the way (the report/delete race backstop).</param>
public sealed record ListingPurgeResult(PurgeOutcome Outcome, int OrphanReportsScrubbed = 0);

/// <summary>The size of the purge queue.</summary>
/// <param name="Pending">Soft-deleted listings still present.</param>
/// <param name="OldestDeletedAt">When the oldest of them was soft-deleted; <see langword="null"/> when none waits.</param>
public sealed record PurgeBacklog(int Pending, DateTimeOffset? OldestDeletedAt);
