using Main.Application.ContactRequests;
using Main.Domain.ContactRequests;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.ContactRequests;

/// <summary>
/// The write side of contact requests over EF Core. Requests are loaded tracked, so the row version is the concurrency token of the
/// save; the unit of work writes them in the transaction of the change that needs them. The Accepted-request delete is a set-based
/// statement inside that transaction. The query builders are internal so unit tests can pin their shape; the SQL is a manual check.
/// </summary>
internal sealed class EfContactRequestRepository(MainDbContext db) : IContactRequestRepository
{
    public void Add(ContactRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        db.ContactRequests.Add(request);
    }

    public Task<ContactRequest?> GetForUpdateAsync(Guid requestId, CancellationToken cancellationToken) =>
        db.ContactRequests.Include(request => request.Attachments).FirstOrDefaultAsync(request => request.Id == requestId, cancellationToken);

    public async Task<IReadOnlyList<ContactRequest>> GetPairForUpdateAsync(Guid requesterId, Guid targetListingId, DateTimeOffset endedSince, CancellationToken cancellationToken) =>
        await PairRequests(requesterId, targetListingId, endedSince).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ContactRequest>> GetOpenForTargetAsync(Guid listingId, CancellationToken cancellationToken) =>
        await OpenForTarget(listingId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ContactRequest>> GetOpenWithAttachmentAsync(Guid listingId, CancellationToken cancellationToken) =>
        await OpenWithAttachment(listingId).ToListAsync(cancellationToken);

    public Task<int> DeleteAcceptedForTargetAsync(Guid listingId, CancellationToken cancellationToken) =>
        AcceptedForTarget(listingId).ExecuteDeleteAsync(cancellationToken);

    public Task<ContactRequestHeader?> GetHeaderAsync(Guid requestId, CancellationToken cancellationToken) =>
        Header(requestId).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetAttachedListingIdsAsync(Guid requestId, CancellationToken cancellationToken) =>
        await AttachedIds(requestId).ToListAsync(cancellationToken);

    public async Task<bool> TryAcceptAsync(Guid requestId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await AcceptableOpen(requestId, now).ExecuteUpdateAsync(
            set => set
                .SetProperty(request => request.Status, ContactRequestStatus.Accepted)
                .SetProperty(request => request.AcceptedAt, (DateTimeOffset?)now)
                .SetProperty(request => request.ClosedAt, (DateTimeOffset?)now),
            cancellationToken) == 1;

    public async Task<bool> TryDeclineAsync(Guid requestId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await StillOpen(requestId, now).ExecuteUpdateAsync(
            set => set
                .SetProperty(request => request.Status, ContactRequestStatus.Declined)
                .SetProperty(request => request.ClosedAt, (DateTimeOffset?)now),
            cancellationToken) == 1;

    public async Task<bool> TryCancelAsync(Guid requestId, CancelReason reason, DateTimeOffset now, CancellationToken cancellationToken) =>
        await StillOpen(requestId, now).ExecuteUpdateAsync(
            set => set
                .SetProperty(request => request.Status, ContactRequestStatus.Cancelled)
                .SetProperty(request => request.CancelReason, (CancelReason?)reason)
                .SetProperty(request => request.ClosedAt, (DateTimeOffset?)now),
            cancellationToken) == 1;

    public async Task<bool> TryExpireAsync(Guid requestId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await OverdueOpen(requestId, now).ExecuteUpdateAsync(
            set => set
                .SetProperty(request => request.Status, ContactRequestStatus.Expired)
                .SetProperty(request => request.ClosedAt, request => (DateTimeOffset?)request.ExpiresAt),
            cancellationToken) == 1;

    /// <summary>The header of one request (not tracked).</summary>
    internal IQueryable<ContactRequestHeader> Header(Guid requestId) =>
        db.ContactRequests.AsNoTracking()
            .Where(request => request.Id == requestId)
            .Select(request => new ContactRequestHeader(
                request.Id,
                request.AuthorId,
                request.RequesterId,
                request.TargetListingId,
                request.Status,
                request.CancelReason,
                request.ExpiresAt,
                request.ClosedAt));

    /// <summary>The ids of the listings a request attaches, in the requester's order.</summary>
    internal IQueryable<Guid> AttachedIds(Guid requestId) =>
        db.Set<ContactRequestListing>().AsNoTracking()
            .Where(attachment => attachment.ContactRequestId == requestId)
            .OrderBy(attachment => attachment.Position)
            .Select(attachment => attachment.ListingId);

    /// <summary>The request when it is still Open and not past its expiry at <paramref name="now"/> (the condition of decline and cancel).</summary>
    internal IQueryable<ContactRequest> StillOpen(Guid requestId, DateTimeOffset now) =>
        db.ContactRequests.Where(request => request.Id == requestId && request.Status == ContactRequestStatus.Open && request.ExpiresAt > now);

    /// <summary>The request when it may be accepted: still Open, not past its expiry, target Active and not deleted, and at least one attached listing Active and not deleted.</summary>
    internal IQueryable<ContactRequest> AcceptableOpen(Guid requestId, DateTimeOffset now) =>
        StillOpen(requestId, now)
            .Where(request => db.Listings.Any(listing => listing.Id == request.TargetListingId && listing.Status == ListingStatus.Active && !listing.IsDeleted)
                && request.Attachments.Any(attachment => db.Listings.Any(listing => listing.Id == attachment.ListingId && listing.Status == ListingStatus.Active && !listing.IsDeleted)));

    /// <summary>The request when it is stored as Open and its expiry time has come.</summary>
    internal IQueryable<ContactRequest> OverdueOpen(Guid requestId, DateTimeOffset now) =>
        db.ContactRequests.Where(request => request.Id == requestId && request.Status == ContactRequestStatus.Open && request.ExpiresAt <= now);

    /// <summary>The tracked requests of one requester about one listing that are Open or Accepted, or ended at or after the given time.</summary>
    internal IQueryable<ContactRequest> PairRequests(Guid requesterId, Guid targetListingId, DateTimeOffset endedSince) =>
        db.ContactRequests
            .Where(request => request.RequesterId == requesterId
                && request.TargetListingId == targetListingId
                && (request.Status == ContactRequestStatus.Open || request.Status == ContactRequestStatus.Accepted || request.ClosedAt >= endedSince));

    /// <summary>The tracked requests about the listing that are stored as Open.</summary>
    internal IQueryable<ContactRequest> OpenForTarget(Guid listingId) =>
        db.ContactRequests.Where(request => request.TargetListingId == listingId && request.Status == ContactRequestStatus.Open);

    /// <summary>The tracked requests stored as Open that attach the listing but do not ask about it, with all their attachments.</summary>
    internal IQueryable<ContactRequest> OpenWithAttachment(Guid listingId) =>
        db.ContactRequests
            .Include(request => request.Attachments)
            .Where(request => request.Status == ContactRequestStatus.Open
                && request.TargetListingId != listingId
                && request.Attachments.Any(attachment => attachment.ListingId == listingId));

    /// <summary>The Accepted requests about the listing.</summary>
    internal IQueryable<ContactRequest> AcceptedForTarget(Guid listingId) =>
        db.ContactRequests.Where(request => request.TargetListingId == listingId && request.Status == ContactRequestStatus.Accepted);
}
