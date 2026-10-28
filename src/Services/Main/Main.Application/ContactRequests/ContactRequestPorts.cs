using Main.Domain.ContactRequests;
using Main.Domain.Listings;

namespace Main.Application.ContactRequests;

/// <summary>The public columns of a listing as a contact card needs them (the mapper decides what leaves Main).</summary>
public sealed record ContactCardRow(
    Guid Id,
    string Title,
    ListingType Type,
    Species Species,
    string AreaText,
    DateOnly OccurredOn,
    bool SightingOnly,
    Guid? ThumbnailPhotoId,
    bool Available);

/// <summary>One request as a list row needs it, with its target card.</summary>
public sealed record ContactRequestRow(
    Guid Id,
    Guid AuthorId,
    Guid RequesterId,
    ContactRequestStatus Status,
    CancelReason? CancelReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? ClosedAt,
    ContactCardRow Target,
    int AttachedCount);

/// <summary>A page of rows and the number of rows in the box.</summary>
public sealed record ContactRequestPageRows(IReadOnlyList<ContactRequestRow> Items, int Total);

/// <summary>One request with the requester's attached listings in the order they chose.</summary>
public sealed record ContactRequestDetailRow(ContactRequestRow Request, IReadOnlyList<ContactCardRow> Attached);

/// <summary>What the checks of a request need to know about a listing.</summary>
/// <param name="Id">The listing id.</param>
/// <param name="AuthorId">Its author.</param>
/// <param name="Status">Active, Closed or Removed.</param>
/// <param name="IsDeleted">Soft-deleted by its owner.</param>
/// <param name="AuthorErased">The author's account was erased (a tombstone).</param>
public sealed record ContactListingFacts(Guid Id, Guid AuthorId, ListingStatus Status, bool IsDeleted, bool AuthorErased)
{
    /// <summary>Active and not deleted: the only state in which a listing can be asked about or attached.</summary>
    public bool IsAvailable => Status == ListingStatus.Active && !IsDeleted;
}

/// <summary>The earlier requests of one requester about one listing, as the rules about repeating a request need them.</summary>
public sealed record PairEntry(ContactRequestStatus Status, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? ClosedAt);

/// <summary>How many requests a person sent in a window and when the oldest of them was sent.</summary>
public sealed record RequestUsage(int Count, DateTimeOffset? Oldest);

/// <summary>
/// The read side of contact requests: <c>AsNoTracking</c> projections to plain rows. The participant filter is part of the query, so
/// a request the person is not a party of is simply not found.
/// </summary>
public interface IContactRequestQueries
{
    /// <summary>True when the account was erased (a tombstone exists): every call with its still-valid token answers 401.</summary>
    Task<bool> IsAccountErasedAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The facts of the listings that exist (unknown ids are left out).</summary>
    Task<IReadOnlyList<ContactListingFacts>> GetListingFactsAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken);

    /// <summary>
    /// The requests of <paramref name="requesterId"/> about the listing that are Open or Accepted, or ended at or after
    /// <paramref name="endedSince"/> (the cool-down window).
    /// </summary>
    Task<IReadOnlyList<PairEntry>> GetPairEntriesAsync(Guid requesterId, Guid targetListingId, DateTimeOffset endedSince, CancellationToken cancellationToken);

    /// <summary>The requests the person sent at or after <paramref name="since"/>, whatever became of them (cancelled and withdrawn ones count).</summary>
    Task<RequestUsage> GetUsageAsync(Guid requesterId, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>The person's own Active, not deleted listings as cards, newest first, at most <paramref name="max"/>.</summary>
    Task<IReadOnlyList<ContactCardRow>> GetOwnActiveCardsAsync(Guid userId, int max, CancellationToken cancellationToken);

    /// <summary>One page of the person's box, newest first.</summary>
    Task<ContactRequestPageRows> GetPageAsync(Guid userId, ContactBox box, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>The request with its attached cards, or <see langword="null"/> when it does not exist or the person is neither its requester nor its author.</summary>
    Task<ContactRequestDetailRow?> GetDetailAsync(Guid requestId, Guid userId, CancellationToken cancellationToken);

    /// <summary>The author's requests that are Open and not past their expiry at <paramref name="now"/>.</summary>
    Task<int> CountReceivedOpenAsync(Guid authorId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Of the given listing ids, those that are Active and not deleted.</summary>
    Task<IReadOnlySet<Guid>> GetAvailableListingIdsAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken);
}

/// <summary>
/// The write side: requests are loaded tracked (the row version is the concurrency token) and written by the unit of work's save, in the
/// same transaction as the change that needs them.
/// </summary>
public interface IContactRequestRepository
{
    /// <summary>Starts tracking a new request with its attachments. Nothing is written before the unit of work's save.</summary>
    void Add(ContactRequest request);

    /// <summary>The request with its attachments for a change, or <see langword="null"/> when the id is unknown.</summary>
    Task<ContactRequest?> GetForUpdateAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>The tracked requests of the pair that are Open or Accepted, or ended at or after <paramref name="endedSince"/>.</summary>
    Task<IReadOnlyList<ContactRequest>> GetPairForUpdateAsync(Guid requesterId, Guid targetListingId, DateTimeOffset endedSince, CancellationToken cancellationToken);

    /// <summary>The tracked requests whose target is the listing and that are stored as Open.</summary>
    Task<IReadOnlyList<ContactRequest>> GetOpenForTargetAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary>The tracked requests stored as Open that attach the listing (and do not ask about it), with all their attachments.</summary>
    Task<IReadOnlyList<ContactRequest>> GetOpenWithAttachmentAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary>Deletes the Accepted requests about the listing (the owner deleted it, BR-8); their attachments and mails go with them. Returns the number of rows.</summary>
    Task<int> DeleteAcceptedForTargetAsync(Guid listingId, CancellationToken cancellationToken);
}
