using Main.Domain.Moderation;

namespace Main.Application.Abstractions;

/// <summary>The write side of listing reports (US-6, US-7). Reads for the moderation screens use <see cref="IModerationQueries"/>.</summary>
public interface IReportRepository
{
    /// <summary>Starts tracking a new report. Nothing is written before <see cref="IUnitOfWork.SaveChangesAsync"/>.</summary>
    void Add(ListingReport report);

    /// <summary>
    /// Locks the listing row for the rest of the transaction and tells whether the listing still exists, is Active and is not deleted (FEAT-028). A report row has no foreign key to the
    /// listing any more, so this is what keeps a report from being filed against a listing the purge is deleting: the purge locks the same row first, so one of the two waits for the other.
    /// </summary>
    Task<bool> LockActiveListingAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary>True when this user already reported this listing (the unique index is the real guard; this makes the common case cheap).</summary>
    Task<bool> ExistsAsync(Guid listingId, Guid reporterId, CancellationToken cancellationToken);

    /// <summary>The user's reports filed since <paramref name="since"/> (any listing, resolved or not): the count and the time of the oldest.</summary>
    Task<ReporterActivity> GetActivityAsync(Guid reporterId, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>The unresolved reports of a listing, tracked, so a moderator's action can resolve them in the same save.</summary>
    Task<IReadOnlyList<ListingReport>> GetOpenAsync(Guid listingId, CancellationToken cancellationToken);
}

/// <summary>What a reporter filed inside a window.</summary>
/// <param name="Count">The number of reports.</param>
/// <param name="Oldest">When the oldest of them was filed; the limit frees a slot an hour after it.</param>
public sealed record ReporterActivity(int Count, DateTimeOffset? Oldest);

/// <summary>The append-only audit trail of moderator actions. There is deliberately no way to change or remove an entry (risk R-6).</summary>
public interface IModerationAuditWriter
{
    /// <summary>Starts tracking a new audit entry; it is written with the unit of work's save.</summary>
    void Add(ModerationAction action);

    /// <summary>True when the audit entry with this id is stored (a retry after an unclear commit asks whether its own entry made it).</summary>
    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>A save violated a unique index (for example a second report of the same listing by the same user). Carries no database message.</summary>
public sealed class UniqueConstraintViolationException : Exception
{
    public UniqueConstraintViolationException()
        : base("A unique constraint was violated.")
    {
    }

    public UniqueConstraintViolationException(string message)
        : base(message)
    {
    }

    public UniqueConstraintViolationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
