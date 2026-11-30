using Main.Domain.MatchNotices;

namespace Main.Application.MatchEmails;

/// <summary>A directed pair: the recipient's own listing and the counterpart.</summary>
public readonly record struct PairKey(Guid ListingId, Guid CounterpartListingId);

/// <summary>
/// What the eligibility rules need to know about one directed pair at one moment (ids and flags only: no title, chip, address or coordinates).
/// <see cref="Known"/> is false when a listing of the pair does not exist (hard-deleted).
/// </summary>
public sealed record PairFacts(
    PairKey Pair,
    bool Known,
    Guid RecipientUserId,
    bool ListingLive,
    bool CounterpartLive,
    bool OppositeTypes,
    bool SameAuthor,
    bool RecipientKnown,
    bool RecipientErased,
    bool RecipientVerified,
    bool AiOptedIn,
    bool Dismissed,
    bool ChipHold);

/// <summary>Reads what the eligibility rules and the planner need from Main's own tables (no write).</summary>
public interface IMatchEligibilityQueries
{
    /// <summary>Active, not deleted listings whose chip match started at or after <paramref name="since"/>, oldest first, at most <paramref name="take"/>.</summary>
    Task<IReadOnlyList<Guid>> GetChipSeedsAsync(DateTimeOffset since, int take, CancellationToken cancellationToken);

    /// <summary>The facts of each directed pair, in one go. A pair with an unknown listing comes back with <see cref="PairFacts.Known"/> false.</summary>
    Task<IReadOnlyList<PairFacts>> GetFactsAsync(IReadOnlyCollection<PairKey> pairs, CancellationToken cancellationToken);
}

/// <summary>The match-mail ledger and its cursor (<c>main.MatchNotices</c>, <c>main.MatchNoticeCursor</c>). Used inside a unit of work; changes are saved with it.</summary>
public interface IMatchNoticeStore
{
    /// <summary>The cursor, or <see langword="null"/> while the baseline has not been recorded.</summary>
    Task<MatchNoticeCursor?> GetCursorAsync(CancellationToken cancellationToken);

    /// <summary>Adds the cursor (the baseline) or moves the watermark of the existing one forward.</summary>
    Task SetCursorAsync(DateTimeOffset watermark, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Which of the directed pairs already have a ledger row of the source.</summary>
    Task<IReadOnlySet<PairKey>> GetExistingAsync(MatchNoticeSource source, IReadOnlyCollection<PairKey> pairs, CancellationToken cancellationToken);

    /// <summary>The pending (tracked) AI notices of one listing.</summary>
    Task<IReadOnlyList<MatchNotice>> GetPendingAiForListingAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary>The pending (tracked) notices of the source, oldest first, at most <paramref name="take"/>.</summary>
    Task<IReadOnlyList<MatchNotice>> GetPendingAsync(MatchNoticeSource source, int take, CancellationToken cancellationToken);

    /// <summary>How many notices of the source the recipient had queued since <paramref name="since"/>.</summary>
    Task<int> CountQueuedAsync(Guid recipientUserId, MatchNoticeSource source, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>The times the notices queued since <paramref name="since"/> (both sources) were queued.</summary>
    Task<IReadOnlyList<DateTimeOffset>> GetQueuedTimesAsync(DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>How many notices are pending and when the oldest was detected (the gauge).</summary>
    Task<(int Count, DateTimeOffset? Oldest)> GetPendingSummaryAsync(CancellationToken cancellationToken);

    /// <summary>Adds a notice (saved with the unit of work).</summary>
    void Add(MatchNotice notice);

    /// <summary>Deletes the ledger rows where the listing is either side, and the match mails queued for them. Used by the listing delete and the erasure.</summary>
    Task<int> DeleteForListingAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary>Deletes the ledger rows of a recipient and the match mails queued for them (account erasure).</summary>
    Task<int> DeleteForRecipientAsync(Guid recipientUserId, CancellationToken cancellationToken);
}

/// <summary>One result document that changed.</summary>
public sealed record ChangedResult(Guid ListingId, DateTimeOffset LastModified);

/// <summary>Lists the AI result documents that changed since a time (<c>ai-results/matches/</c>), oldest first.</summary>
public interface IAiResultsChangeFeed
{
    /// <summary>
    /// The documents with a last-modified time at or after <paramref name="since"/>, oldest first, at most <paramref name="max"/>. Never throws for a
    /// storage problem: it returns <see langword="null"/> (the pass is retried).
    /// </summary>
    Task<IReadOnlyList<ChangedResult>?> ListChangedAsync(DateTimeOffset since, int max, CancellationToken cancellationToken);
}

/// <summary>Wakes the planner (a chip-bearing listing was saved). Never blocks.</summary>
public interface IMatchMailSignal
{
    /// <summary>Tells the planner to look for chip matches now. Call it after the commit.</summary>
    void Notify();
}

/// <summary>One pass of the planner (chip sweep, results scan, queue pass).</summary>
public interface IMatchMailPass
{
    /// <summary>Runs one pass. <paramref name="chipSignalled"/> is true when a chip-bearing save woke the planner.</summary>
    Task RunPassAsync(bool chipSignalled, CancellationToken cancellationToken);
}
