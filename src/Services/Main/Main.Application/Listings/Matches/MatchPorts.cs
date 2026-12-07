namespace Main.Application.Listings.Matches;

/// <summary>The outcome of reading a result document.</summary>
public enum AiResultsStatus
{
    /// <summary>The document was read and is valid.</summary>
    Read,

    /// <summary>There is no document (yet).</summary>
    NotFound,

    /// <summary>The document exists but could not be used (storage failure, too large, invalid JSON, schema or id mismatch).</summary>
    Unreadable,
}

/// <summary>One suggested counterpart of the AI service (ids, score, band, days and codes only).</summary>
public sealed record AiMatchItem(Guid CounterpartListingId, double Score, string DistanceBand, int DaysApart, IReadOnlyList<string> Reasons);

/// <summary>The part of the result document Main uses.</summary>
/// <param name="AnalysisState">The analysis state of the listing.</param>
/// <param name="Notice">The notice, when the document carries one.</param>
/// <param name="Matches">The counterparts.</param>
/// <param name="Scoring">The scoring fingerprint the document is on (FEAT-032); <see langword="null"/> when the pairs may still be on an older scale: such a document is recorded without e-mails.</param>
/// <param name="Recomputed">True when the AI service rewrote the document because a scoring or text setting changed, not because a listing changed (FEAT-032): its strong pairs are recorded without e-mails.</param>
public sealed record AiMatchesDocument(string AnalysisState, string? Notice, IReadOnlyList<AiMatchItem> Matches, bool Recomputed = false, string? Scoring = null);

/// <summary>The result of <see cref="IAiResultsReader.ReadMatchesAsync"/>.</summary>
public sealed record AiResultsRead(AiResultsStatus Status, AiMatchesDocument? Document)
{
    public static AiResultsRead NotFound { get; } = new(AiResultsStatus.NotFound, null);

    public static AiResultsRead Unreadable { get; } = new(AiResultsStatus.Unreadable, null);
}

/// <summary>Reads the result document <c>ai-results/matches/{id}.json</c> the AI service wrote (ADR-0016). Never throws for storage problems.</summary>
public interface IAiResultsReader
{
    Task<AiResultsRead> ReadMatchesAsync(Guid listingId, CancellationToken cancellationToken);
}

/// <summary>The counterparts an author hid from their own list.</summary>
public interface IMatchDismissals
{
    /// <summary>Adds the dismissal; idempotent.</summary>
    Task AddAsync(Guid listingId, Guid counterpartListingId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Removes the dismissal; idempotent (also when there was none).</summary>
    Task RemoveAsync(Guid listingId, Guid counterpartListingId, CancellationToken cancellationToken);

    /// <summary>Which of <paramref name="counterpartIds"/> the listing's author dismissed.</summary>
    Task<IReadOnlySet<Guid>> GetDismissedAsync(Guid listingId, IReadOnlyCollection<Guid> counterpartIds, CancellationToken cancellationToken);
}

/// <summary>When the author last looked at the matches of a listing (the badge).</summary>
public interface IMatchSeen
{
    /// <summary>Sets the "seen" time of the listing (creates the row when missing). Idempotent and safe for concurrent calls.</summary>
    Task MarkSeenAsync(Guid listingId, DateTimeOffset now, CancellationToken cancellationToken);
}
