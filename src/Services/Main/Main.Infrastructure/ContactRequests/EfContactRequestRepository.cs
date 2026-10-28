using Main.Application.ContactRequests;
using Main.Domain.ContactRequests;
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
