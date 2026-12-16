using Main.Application.ContactRequests;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.ContactRequests;

/// <summary>
/// The read side of contact requests over EF Core: <c>AsNoTracking</c> projections to plain rows. The query builders are internal so
/// unit tests can translate them to SQL text (never executed) and pin their shape: the participant filter is part of the detail query,
/// the card selects public columns only, and no query touches an e-mail address. The SQL itself is verified by the manual checks.
/// </summary>
internal sealed class EfContactRequestQueries(MainDbContext db) : IContactRequestQueries
{
    public Task<bool> IsAccountErasedAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Authors.AsNoTracking().AnyAsync(author => author.UserId == userId && author.ErasedAt != null, cancellationToken);

    public async Task<IReadOnlyList<ContactListingFacts>> GetListingFactsAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listingIds);
        return await ListingFacts([.. listingIds]).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PairEntry>> GetPairEntriesAsync(Guid requesterId, Guid targetListingId, DateTimeOffset endedSince, CancellationToken cancellationToken) =>
        await PairEntries(requesterId, targetListingId, endedSince).ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, MatchContactFacts>> GetMatchContactFactsAsync(
        Guid userId,
        Guid listingId,
        IReadOnlyCollection<Guid> counterpartIds,
        DateTimeOffset now,
        TimeSpan cooldown,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(counterpartIds);

        var ids = counterpartIds.Distinct().ToArray();
        var result = ids.ToDictionary(id => id, _ => MatchContactFacts.None);
        if (ids.Length == 0)
        {
            return result;
        }

        var mine = await MineAbout(userId, ids, now - cooldown).ToListAsync(cancellationToken);
        var reverse = await ReverseAbout(listingId, ids).ToListAsync(cancellationToken);

        foreach (var id in ids)
        {
            result[id] = new MatchContactFacts(
                [.. mine.Where(row => row.TargetListingId == id).Select(row => row.Entry)],
                [.. reverse.Where(row => row.CounterpartListingId == id).Select(row => row.Fact)]);
        }

        return result;
    }

    public async Task<RequestUsage> GetUsageAsync(Guid requesterId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var usage = await Usage(requesterId, since).FirstOrDefaultAsync(cancellationToken);
        return usage ?? new RequestUsage(0, null);
    }

    public async Task<IReadOnlyList<ContactCardRow>> GetOwnActiveCardsAsync(Guid userId, int max, CancellationToken cancellationToken) =>
        await OwnActiveCards(userId, max).ToListAsync(cancellationToken);

    public async Task<ContactRequestPageRows> GetPageAsync(Guid userId, ContactBox box, int page, int pageSize, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var total = await Box(userId, box).CountAsync(cancellationToken);
        if (total == 0)
        {
            return new ContactRequestPageRows([], 0);
        }

        return new ContactRequestPageRows(await PageRows(userId, box, page, pageSize, now).ToListAsync(cancellationToken), total);
    }

    public async Task<ContactRequestDetailRow?> GetDetailAsync(Guid requestId, Guid userId, CancellationToken cancellationToken)
    {
        var request = await DetailRow(requestId, userId).FirstOrDefaultAsync(cancellationToken);
        if (request is null)
        {
            return null;
        }

        // The attached cards go only to the author; the requester's view drops them in the mapper, so they are read for the author only.
        var attached = request.AuthorId == userId ? await AttachedCards(requestId).ToListAsync(cancellationToken) : [];
        return new ContactRequestDetailRow(request, attached);
    }

    public Task<int> CountReceivedOpenAsync(Guid authorId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.ContactRequests.AsNoTracking()
            .CountAsync(request => request.AuthorId == authorId && request.Status == ContactRequestStatus.Open && request.ExpiresAt > now, cancellationToken);

    public async Task<IReadOnlySet<Guid>> GetAvailableListingIdsAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listingIds);

        var ids = listingIds.ToArray();
        var available = await db.Listings.AsNoTracking()
            .Where(listing => ids.Contains(listing.Id) && listing.Status == ListingStatus.Active && !listing.IsDeleted)
            .Select(listing => listing.Id)
            .ToListAsync(cancellationToken);
        return available.ToHashSet();
    }

    public async Task<IReadOnlyDictionary<Guid, EmailDeliveryState>> GetEmailDeliveryAsync(IReadOnlyCollection<Guid> acceptedRequestIds, Guid recipientUserId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(acceptedRequestIds);

        var states = acceptedRequestIds.ToDictionary(id => id, _ => EmailDeliveryState.Sent);
        if (states.Count == 0)
        {
            return states;
        }

        var rows = await DeliveryRows([.. states.Keys], recipientUserId).ToListAsync(cancellationToken);
        foreach (var group in rows.GroupBy(row => row.RequestId))
        {
            // A row that is still being retried wins over a failed one; no row at all means the mail was sent.
            states[group.Key] = group.Any(row => !row.Failed) ? EmailDeliveryState.Pending : EmailDeliveryState.Failed;
        }

        return states;
    }

    /// <summary>One person's own <c>ContactAccepted</c> rows for the given requests (ids and whether it failed for good; nothing else).</summary>
    internal IQueryable<DeliveryRow> DeliveryRows(Guid[] requestIds, Guid recipientUserId) =>
        db.EmailOutbox.AsNoTracking()
            .Where(mail => mail.Kind == EmailKind.ContactAccepted
                && mail.RecipientUserId == recipientUserId
                && mail.ContactRequestId != null
                && requestIds.Contains(mail.ContactRequestId.Value))
            .Select(mail => new DeliveryRow(mail.ContactRequestId!.Value, mail.FailedAt != null));

    /// <summary>The facts of the listings that exist, with whether their author is a tombstone.</summary>
    internal IQueryable<ContactListingFacts> ListingFacts(Guid[] listingIds) =>
        db.Listings.AsNoTracking()
            .Where(listing => listingIds.Contains(listing.Id))
            .Select(listing => new ContactListingFacts(
                listing.Id,
                listing.AuthorId,
                listing.Status,
                listing.IsDeleted,
                db.Authors.Any(author => author.UserId == listing.AuthorId && author.ErasedAt != null)));

    /// <summary>The pair's requests that are Open or Accepted, or ended at or after the given time.</summary>
    internal IQueryable<PairEntry> PairEntries(Guid requesterId, Guid targetListingId, DateTimeOffset endedSince) =>
        db.ContactRequests.AsNoTracking()
            .Where(request => request.RequesterId == requesterId
                && request.TargetListingId == targetListingId
                && (request.Status == ContactRequestStatus.Open || request.Status == ContactRequestStatus.Accepted || request.ClosedAt >= endedSince))
            .Select(request => new PairEntry(request.Status, request.CreatedAt, request.ExpiresAt, request.ClosedAt));

    /// <summary>The person's own requests about the given counterpart listings that are Open or Accepted or ended at or after the given time.</summary>
    internal IQueryable<MineRow> MineAbout(Guid requesterId, Guid[] counterpartIds, DateTimeOffset endedSince) =>
        db.ContactRequests.AsNoTracking()
            .Where(request => request.RequesterId == requesterId
                && counterpartIds.Contains(request.TargetListingId)
                && (request.Status == ContactRequestStatus.Open || request.Status == ContactRequestStatus.Accepted || request.ClosedAt >= endedSince))
            .Select(request => new MineRow(request.TargetListingId, new PairEntry(request.Status, request.CreatedAt, request.ExpiresAt, request.ClosedAt)));

    /// <summary>
    /// The requests the counterparts' authors sent about the given own listing that bear on the pair: Accepted ones of any origin, and Open match confirmations
    /// that attach the counterpart. A counterpart whose author sent nothing is simply absent.
    /// </summary>
    internal IQueryable<ReverseRow> ReverseAbout(Guid listingId, Guid[] counterpartIds) =>
        from counterpart in db.Listings.AsNoTracking()
        where counterpartIds.Contains(counterpart.Id)
        join request in db.ContactRequests.AsNoTracking() on counterpart.AuthorId equals request.RequesterId
        where request.TargetListingId == listingId
            && (request.Status == ContactRequestStatus.Accepted
                || (request.Status == ContactRequestStatus.Open
                    && request.Origin == ContactRequestOrigin.MatchConfirmation
                    && request.Attachments.Any(attachment => attachment.ListingId == counterpart.Id)))
        select new ReverseRow(counterpart.Id, new ReverseRequestFact(request.Id, request.Status, request.ExpiresAt));

    /// <summary>How many requests the person sent since the given time (whatever became of them) and when the oldest was sent.</summary>
    internal IQueryable<RequestUsage> Usage(Guid requesterId, DateTimeOffset since) =>
        db.ContactRequests.AsNoTracking()
            .Where(request => request.RequesterId == requesterId && request.CreatedAt >= since)
            .GroupBy(_ => 1)
            .Select(group => new RequestUsage(group.Count(), group.Min(request => (DateTimeOffset?)request.CreatedAt)));

    /// <summary>The person's own Active, not deleted listings, newest first. Public columns only.</summary>
    internal IQueryable<ContactCardRow> OwnActiveCards(Guid userId, int max) =>
        db.Listings.AsNoTracking()
            .Where(listing => listing.AuthorId == userId && listing.Status == ListingStatus.Active && !listing.IsDeleted)
            .OrderByDescending(listing => listing.CreatedAt)
            .ThenByDescending(listing => listing.Id)
            .Take(max)
            .Select(listing => new ContactCardRow(
                listing.Id,
                listing.Title,
                listing.Type,
                listing.Species,
                listing.AreaText,
                listing.OccurredOn,
                listing.SightingOnly,
                listing.Photos.OrderBy(photo => photo.Position).Select(photo => (Guid?)photo.Id).FirstOrDefault(),
                true));

    /// <summary>The requests in the person's box (the identity filter is the caller's, never a parameter of the request).</summary>
    internal IQueryable<ContactRequest> Box(Guid userId, ContactBox box) =>
        box == ContactBox.Received
            ? db.ContactRequests.AsNoTracking().Where(request => request.AuthorId == userId)
            : db.ContactRequests.AsNoTracking().Where(request => request.RequesterId == userId);

    /// <summary>
    /// One page of the box with the target card: open in effect (stored Open and <c>ExpiresAt &gt; now</c>) first, then the rest, newest first
    /// with the id as tie-break inside each group. The key never uses Status, ClosedAt or CancelReason, so the sender cannot tell why a request ended.
    /// </summary>
    internal IQueryable<ContactRequestRow> PageRows(Guid userId, ContactBox box, int page, int pageSize, DateTimeOffset now) =>
        (from request in Box(userId, box)
         join listing in db.Listings.AsNoTracking() on request.TargetListingId equals listing.Id
         orderby (request.Status == ContactRequestStatus.Open && request.ExpiresAt > now ? 0 : 1), request.CreatedAt descending, request.Id descending
         select new ContactRequestRow(
             request.Id,
             request.AuthorId,
             request.RequesterId,
             request.Status,
             request.CancelReason,
             request.CreatedAt,
             request.ExpiresAt,
             request.ClosedAt,
             new ContactCardRow(
                 listing.Id,
                 listing.Title,
                 listing.Type,
                 listing.Species,
                 listing.AreaText,
                 listing.OccurredOn,
                 listing.SightingOnly,
                 listing.Photos.OrderBy(photo => photo.Position).Select(photo => (Guid?)photo.Id).FirstOrDefault(),
                 listing.Status == ListingStatus.Active && !listing.IsDeleted),
             request.Attachments.Count,
             request.Origin))
        .Skip((page - 1) * pageSize)
        .Take(pageSize);

    /// <summary>One request, only when the person is its requester or its author.</summary>
    internal IQueryable<ContactRequestRow> DetailRow(Guid requestId, Guid userId) =>
        from request in db.ContactRequests.AsNoTracking()
        where request.Id == requestId && (request.AuthorId == userId || request.RequesterId == userId)
        join listing in db.Listings.AsNoTracking() on request.TargetListingId equals listing.Id
        select new ContactRequestRow(
            request.Id,
            request.AuthorId,
            request.RequesterId,
            request.Status,
            request.CancelReason,
            request.CreatedAt,
            request.ExpiresAt,
            request.ClosedAt,
            new ContactCardRow(
                listing.Id,
                listing.Title,
                listing.Type,
                listing.Species,
                listing.AreaText,
                listing.OccurredOn,
                listing.SightingOnly,
                listing.Photos.OrderBy(photo => photo.Position).Select(photo => (Guid?)photo.Id).FirstOrDefault(),
                listing.Status == ListingStatus.Active && !listing.IsDeleted),
            request.Attachments.Count,
            request.Origin);

    /// <summary>The requester's attached listings in the order they chose, as cards (the mapper strips an unavailable one to its id).</summary>
    internal IQueryable<ContactCardRow> AttachedCards(Guid requestId) =>
        from attachment in db.Set<ContactRequestListing>().AsNoTracking()
        where attachment.ContactRequestId == requestId
        join listing in db.Listings.AsNoTracking() on attachment.ListingId equals listing.Id
        orderby attachment.Position
        select new ContactCardRow(
            listing.Id,
            listing.Title,
            listing.Type,
            listing.Species,
            listing.AreaText,
            listing.OccurredOn,
            listing.SightingOnly,
            listing.Photos.OrderBy(photo => photo.Position).Select(photo => (Guid?)photo.Id).FirstOrDefault(),
            listing.Status == ListingStatus.Active && !listing.IsDeleted);
}

/// <summary>One of a person's own accepted-mail rows: the request and whether it failed for good.</summary>
internal sealed record DeliveryRow(Guid RequestId, bool Failed);

/// <summary>One of the person's own requests about a counterpart listing, as a pair entry.</summary>
internal sealed record MineRow(Guid TargetListingId, PairEntry Entry);

/// <summary>A request of a counterpart's author about the own listing, with the counterpart listing it bears on.</summary>
internal sealed record ReverseRow(Guid CounterpartListingId, ReverseRequestFact Fact);
