using System.Linq.Expressions;
using Main.Application.Abstractions;
using Main.Application.Erasure;
using Main.Domain.Authors;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Main.Domain.Listings;
using Main.Infrastructure.Outbox;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Erasure;

/// <summary>
/// The data steps of an account erasure over EF Core (FEAT-010). Deletes and updates are set-based statements (<c>ExecuteDelete</c> /
/// <c>ExecuteUpdate</c>) that run inside the open transaction of the unit of work; nothing is loaded into the change tracker except the
/// author row and the new folder rows, which the unit of work's save writes. Every method is idempotent.
/// <para>
/// The SQL of these statements is verified by the manual check against the dev database; the shapes of the queries that need care
/// (the outbox payload match) are unit-tested through <c>ToQueryString</c>.
/// </para>
/// </summary>
internal sealed class EfUserErasureStore(MainDbContext db, ISequentialIdGenerator ids) : IUserErasureStore
{
    /// <summary>How many listing ids one outbox statement matches (one <c>LIKE</c> per id).</summary>
    internal const int OutboxBatchSize = 50;

    public async Task UpsertErasedAuthorAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // Tracked on purpose: the tombstone is written by the unit of work's save, in the same transaction as the deletes.
        var author = await db.Authors.FirstOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);
        if (author is null)
        {
            db.Authors.Add(Author.CreateErased(userId, now));
            return;
        }

        author.Erase(now);
    }

    public async Task<IReadOnlyList<Guid>> GetListingIdsAsync(Guid userId, CancellationToken cancellationToken) =>
        await ListingIds(userId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetRequestersOfOpenRequestsAsync(Guid userId, CancellationToken cancellationToken) =>
        await OpenRequestersAsking(userId).ToListAsync(cancellationToken);

    public Task<int> DeleteContactRequestsAsync(Guid userId, CancellationToken cancellationToken) =>
        ContactRequestsOf(userId).ExecuteDeleteAsync(cancellationToken);

    public Task<int> DeletePendingEmailsAsync(Guid userId, CancellationToken cancellationToken) =>
        EmailRowsOf(userId).ExecuteDeleteAsync(cancellationToken);

    public Task<int> QueueNeutralNotAcceptedAsync(IReadOnlyCollection<Guid> requesterIds, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(requesterIds);

        // Tracked on purpose: the rows are written by the unit of work's save, in the same transaction as the deletes. They name no request
        // and no counterpart, so a mail carries no listing data (the listing is erased in the same step).
        var distinct = requesterIds.Distinct().ToList();
        foreach (var requesterId in distinct)
        {
            db.EmailOutbox.Add(EmailOutboxItem.Create(ids.NewId(), EmailKind.ContactNotAcceptedNeutral, requesterId, null, null, now));
        }

        return Task.FromResult(distinct.Count);
    }

    public Task<int> DeleteReportsOfAuthorListingsAsync(Guid userId, CancellationToken cancellationToken) =>
        ReportsAboutListingsOf(userId).ExecuteDeleteAsync(cancellationToken);

    public async Task<int> DeleteListingStateMessagesAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listingIds);

        var deleted = 0;
        foreach (var batch in listingIds.Chunk(OutboxBatchSize))
        {
            deleted += await ListingStateMessages(batch).ExecuteDeleteAsync(cancellationToken);
        }

        return deleted;
    }

    public async Task<IReadOnlyList<ErasedChipListing>> GetActiveChipListingsAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Listings
            .AsNoTracking()
            .Where(listing => listing.AuthorId == userId && !listing.IsDeleted && listing.Status == ListingStatus.Active && listing.ChipNumber != null)
            .Select(listing => new ErasedChipListing(listing.Id, listing.Type, listing.ChipNumber!))
            .ToListAsync(cancellationToken);

    public async Task<int> DeleteMatchDataAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listingIds);

        var deleted = 0;
        foreach (var batch in listingIds.Chunk(OutboxBatchSize))
        {
            // Dismissals in both directions: the ones the user made and the ones other people made about the erased listings.
            deleted += await db.MatchDismissals.Where(row => batch.Contains(row.ListingId) || batch.Contains(row.CounterpartListingId)).ExecuteDeleteAsync(cancellationToken);
            deleted += await db.MatchSeen.Where(row => batch.Contains(row.ListingId)).ExecuteDeleteAsync(cancellationToken);

            // FEAT-025: the match-mail ledger rows on either side of the erased listings, after the match mails that still wait for them (the outbox row has a key to the notice).
            await db.EmailOutbox
                .Where(item => item.MatchNoticeId != null && db.MatchNotices.Any(notice => notice.Id == item.MatchNoticeId && (batch.Contains(notice.ListingId) || batch.Contains(notice.CounterpartListingId))))
                .ExecuteDeleteAsync(cancellationToken);
            deleted += await db.MatchNotices.Where(row => batch.Contains(row.ListingId) || batch.Contains(row.CounterpartListingId)).ExecuteDeleteAsync(cancellationToken);
            deleted += await db.ListingAiSignals.Where(row => batch.Contains(row.ListingId)).ExecuteDeleteAsync(cancellationToken);
        }

        return deleted;
    }

    public async Task<int> DeleteListingsAsync(Guid userId, CancellationToken cancellationToken)
    {
        // FEAT-028: the quota ledger holds the user's id, so it goes with the user's listings.
        await CreationLedgerOf(userId).ExecuteDeleteAsync(cancellationToken);
        return await db.Listings.Where(listing => listing.AuthorId == userId).ExecuteDeleteAsync(cancellationToken);
    }

    public Task NullReporterCommentsAsync(Guid userId, CancellationToken cancellationToken) =>
        db.ListingReports
            .Where(report => report.ReporterId == userId && report.Comment != null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(report => report.Comment, (string?)null), cancellationToken);

    public Task NullActorEmailsAsync(Guid userId, CancellationToken cancellationToken) =>
        db.ModerationActions
            .Where(action => action.ActorUserId == userId && action.ActorEmail != null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(action => action.ActorEmail, (string?)null), cancellationToken);

    public async Task AddFolderErasuresAsync(IReadOnlyCollection<Guid> listingIds, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listingIds);

        if (listingIds.Count == 0)
        {
            return;
        }

        var existing = (await db.PhotoFolderErasures
            .AsNoTracking()
            .Where(erasure => listingIds.Contains(erasure.ListingId))
            .Select(erasure => erasure.ListingId)
            .ToListAsync(cancellationToken)).ToHashSet();

        db.PhotoFolderErasures.AddRange(listingIds.Where(id => !existing.Contains(id)).Select(id => new PhotoFolderErasure(id, now)));
    }

    /// <summary>Holds one match text; reading it through a member of a constant makes EF treat it as a parameter.</summary>
    private sealed record Needle(string Value);

    /// <summary>The ids of every listing of the author, soft-deleted ones included (no query filter exists).</summary>
    internal IQueryable<Guid> ListingIds(Guid userId) =>
        db.Listings.AsNoTracking().Where(listing => listing.AuthorId == userId).Select(listing => listing.Id);

    /// <summary>
    /// The people who must still be told that a request to the user is not accepted: the requesters of the user's Open requests, and those
    /// whose request already ended but whose <c>ContactNotAccepted</c> mail is still unsent (the erasure deletes that mail with the request).
    /// Never the user themselves; a requester whose mail was sent already is not told twice.
    /// </summary>
    internal IQueryable<Guid> OpenRequestersAsking(Guid userId) =>
        db.ContactRequests.AsNoTracking()
            .Where(request => request.AuthorId == userId
                && request.RequesterId != userId
                && (request.Status == ContactRequestStatus.Open
                    || db.EmailOutbox.Any(mail => mail.ContactRequestId == request.Id
                        && mail.Kind == EmailKind.ContactNotAccepted
                        && mail.RecipientUserId == request.RequesterId
                        && mail.FailedAt == null)))
            .Select(request => request.RequesterId)
            .Distinct();

    /// <summary>Every request of the user as requester or author, or about one of the user's listings.</summary>
    internal IQueryable<ContactRequest> ContactRequestsOf(Guid userId) =>
        db.ContactRequests.Where(request => request.RequesterId == userId
            || request.AuthorId == userId
            || db.Listings.Any(listing => listing.Id == request.TargetListingId && listing.AuthorId == userId));

    /// <summary>The queued e-mails that name the user as recipient or counterpart, failed ones included.</summary>
    internal IQueryable<EmailOutboxItem> EmailRowsOf(Guid userId) =>
        db.EmailOutbox.Where(item => item.RecipientUserId == userId || item.CounterpartUserId == userId);

    /// <summary>The user's rows of the creation ledger (FEAT-028): ids and time only, but it names the user, so the erasure removes it.</summary>
    internal IQueryable<ListingCreation> CreationLedgerOf(Guid userId) =>
        db.ListingCreations.Where(creation => creation.AuthorId == userId);

    /// <summary>The reports (by anyone) about the author's listings.</summary>
    internal IQueryable<Main.Domain.Moderation.ListingReport> ReportsAboutListingsOf(Guid userId) =>
        db.ListingReports.Where(report => db.Listings.Any(listing => listing.Id == report.ListingId && listing.AuthorId == userId));

    /// <summary>
    /// The <c>ListingStateChangedV1</c> outbox rows (dispatched or not) whose payload names one of the
    /// listings. The payload is JSON written by <see cref="OutboxWriter"/> with camelCase names, so a listing is found by
    /// <c>"listingId":"&lt;id&gt;"</c>. The needles are canonical GUID text built here, never user input.
    /// </summary>
    internal IQueryable<OutboxMessage> ListingStateMessages(IReadOnlyCollection<Guid> listingIds)
    {
        var message = Expression.Parameter(typeof(OutboxMessage), "message");
        var payload = Expression.Property(message, nameof(OutboxMessage.Payload));
        var contains = typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!;

        // The needle is read from a holder object, so EF binds it as a SQL parameter (not an inlined literal) and reuses the compiled
        // query and the SQL plan whatever the ids are.
        Expression? matchesAnyListing = null;
        foreach (var id in listingIds)
        {
            var needle = Expression.Property(Expression.Constant(new Needle($"\"listingId\":\"{id:D}\"")), nameof(Needle.Value));
            Expression matches = Expression.Call(payload, contains, needle);
            matchesAnyListing = matchesAnyListing is null ? matches : Expression.OrElse(matchesAnyListing, matches);
        }

        if (matchesAnyListing is null)
        {
            return db.OutboxMessages.Where(_ => false);
        }

        var isListingState = Expression.Equal(Expression.Property(message, nameof(OutboxMessage.Type)), Expression.Constant(OutboxWriter.ListingStateChangedType));
        var predicate = Expression.Lambda<Func<OutboxMessage, bool>>(Expression.AndAlso(isListingState, matchesAnyListing), message);
        return db.OutboxMessages.Where(predicate);
    }
}
