using AIAnimalFind.Contracts.Ai;
using Main.Domain.Listings;

namespace Main.Infrastructure.Outbox;

/// <summary>The database side of the listing state dispatcher (the outbox rows and the current listing row).</summary>
internal interface IListingStateOutboxStore
{
    /// <summary>The most rows <see cref="GetPendingAsync"/> returns; a full page means there may be more.</summary>
    public const int PageSize = 200;

    /// <summary>The pending <c>ListingStateChangedV1</c>, <c>ListingPurgedV1</c> and <c>ListingErasedV1</c> rows, oldest first (a bounded batch).</summary>
    Task<IReadOnlyList<PendingListingState>> GetPendingAsync(CancellationToken cancellationToken);

    /// <summary>The current row of a listing with its photos, also when soft-deleted; <see langword="null"/> when unknown. No tracking.</summary>
    Task<Listing?> GetListingAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary>The version (<c>rowversion</c> as a number) of the listing's signal row, <see langword="null"/> when it has none (FEAT-017).</summary>
    Task<long?> GetSignalVersionAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary>Marks the rows as delivered.</summary>
    Task MarkDispatchedAsync(IReadOnlyCollection<Guid> outboxIds, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>One pending outbox row.</summary>
/// <param name="OutboxId">The row key.</param>
/// <param name="ListingId">The listing whose document must be written.</param>
/// <param name="TraceParent">The trace parent recorded with the change, if any.</param>
/// <param name="OccurredAt">When the change was committed.</param>
/// <param name="Kind">What the row asks for (default: a state document).</param>
internal sealed record PendingListingState(Guid OutboxId, Guid ListingId, string? TraceParent, DateTimeOffset OccurredAt, PendingKind Kind = PendingKind.State);

/// <summary>The kind of a pending outbox row.</summary>
internal enum PendingKind
{
    /// <summary>A <c>ListingStateChangedV1</c> row: write the state document from the current listing row.</summary>
    State,

    /// <summary>A <c>ListingErasedV1</c> row (ADR-0038): write the erasure tombstone.</summary>
    Erased,

    /// <summary>A <c>ListingPurgedV1</c> row (FEAT-028, ADR-0039): the listing was deleted for good; write the purge tombstone (an erasure tombstone outranks it).</summary>
    Purged,

    /// <summary>A <c>ListingErasedV1</c> row whose payload cannot be read: the listing id is unknown (<see cref="Guid.Empty"/>); the row is closed with a warning.</summary>
    Unreadable,
}

/// <summary>The blob side of the listing state dispatcher: writes the state document with optimistic concurrency.</summary>
internal interface IListingStateWriter
{
    /// <summary>Writes the document unless the stored one is as new or newer (by <see cref="ListingStateV1.Version"/>).</summary>
    /// <exception cref="ListingStateWriteException">Storage could not be reached or kept answering a precondition failure.</exception>
    Task<ListingStateWriteResult> WriteAsync(ListingStateV1 document, CancellationToken cancellationToken);
}

/// <summary>What happened to a write.</summary>
internal enum ListingStateWriteResult
{
    /// <summary>The document was stored.</summary>
    Written,

    /// <summary>The stored document is as new or newer; nothing was written.</summary>
    Stale,
}

/// <summary>The state document could not be written. Carries no storage message, address or token detail.</summary>
internal sealed class ListingStateWriteException : Exception
{
    public ListingStateWriteException()
        : base("The listing state document could not be written.")
    {
    }

    public ListingStateWriteException(string message)
        : base(message)
    {
    }

    public ListingStateWriteException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
