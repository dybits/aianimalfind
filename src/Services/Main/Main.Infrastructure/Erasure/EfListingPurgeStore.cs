using Main.Application.Abstractions;
using Main.Application.Listings.Retention;
using Main.Domain.Email;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Main.Infrastructure.Outbox;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Erasure;

/// <summary>
/// Deletes soft-deleted listings for good (FEAT-028, ADR-0039): one transaction per listing, the row locked first and its deletion flag checked again inside, then set-based
/// statements in the order the foreign keys need (contact requests, match data, outbox rows, report scrub, the listing row with its photo rows), and finally the photo-folder erasure
/// and the purge tombstone request. The moderation audit rows are never touched (append-only trigger, ids and staff data stay). The statements are idempotent, so the retry strategy
/// of the unit of work may repeat the whole unit. The SQL itself is verified by the manual check M-28.1 (unit tests pin the query shapes only, ADR-0006).
/// </summary>
internal sealed class EfListingPurgeStore(MainDbContext db, IUnitOfWork unitOfWork, ISequentialIdGenerator ids, OutboxWriter outbox) : IListingPurgeStore
{
    public async Task<IReadOnlyList<PurgeCandidate>> GetQueueAsync(int max, CancellationToken cancellationToken) =>
        await Queue(max).ToListAsync(cancellationToken);

    public async Task<PurgeBacklog> GetBacklogAsync(CancellationToken cancellationToken)
    {
        var backlog = await Backlog().FirstOrDefaultAsync(cancellationToken);
        return backlog is null ? new PurgeBacklog(0, null) : new PurgeBacklog(backlog.Count, backlog.Oldest);
    }

    public Task<int> PruneCreationLedgerAsync(DateTimeOffset olderThan, CancellationToken cancellationToken) =>
        ExpiredCreations(olderThan).ExecuteDeleteAsync(cancellationToken);

    public async Task<ListingPurgeResult> PurgeAsync(Guid listingId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var outcome = PurgeOutcome.AlreadyGone;
        var orphans = 0;

        await unitOfWork.RunAsync(
            async token =>
            {
                // The operation may run again after a transient fault: start from nothing every time.
                outcome = PurgeOutcome.AlreadyGone;
                orphans = 0;

                var flags = await LockRow(listingId).ToListAsync(token);
                if (flags.Count == 0)
                {
                    return false;
                }

                if (!flags[0])
                {
                    // Never purge a listing that is not soft-deleted (a reopen or restore cannot happen to a deleted one, but the check is the safety net).
                    outcome = PurgeOutcome.NotDeleted;
                    return false;
                }

                // 1. Contact requests about the listing. A requester whose "not accepted" mail is still unsent would lose it with the request, so they get the neutral one.
                var requesters = await RequestersWithUnsentNotAccepted(listingId).ToListAsync(token);
                await RequestsAbout(listingId).ExecuteDeleteAsync(token);
                await AttachmentsNaming(listingId).ExecuteDeleteAsync(token);
                foreach (var requesterId in requesters)
                {
                    db.EmailOutbox.Add(EmailOutboxItem.Create(ids.NewId(), EmailKind.ContactNotAcceptedNeutral, requesterId, null, null, now));
                }

                // 2. Match data on both sides, 3. the state-change outbox rows (the purge tombstone replaces them).
                await ErasureQueries.DeleteMatchDataAsync(db, [listingId], token);
                await ErasureQueries.OutboxMessagesNaming(db, OutboxWriter.ListingStateChangedType, [listingId]).ExecuteDeleteAsync(token);

                // 4. The reports stay as ids, a reason code and times: the comment goes, an open report ends as "listing deleted".
                await CommentedReportsOf(listingId).ExecuteUpdateAsync(ClearComment, token);
                await OpenReportsOf(listingId).ExecuteUpdateAsync(ResolveAsListingDeleted(now), token);

                // 5. The listing row; its photo rows go with it (cascade). The deletion flag is part of the predicate, so nothing else can be deleted.
                await DeletedListing(listingId).ExecuteDeleteAsync(token);

                // 4b. Backstop for the report/delete race: a report inserted after the check above (or any older orphan) is scrubbed the same way.
                orphans = await OrphanReports().Where(report => report.Comment != null).ExecuteUpdateAsync(ClearComment, token);
                await OrphanReports().Where(report => report.ResolvedAt == null).ExecuteUpdateAsync(ResolveAsListingDeleted(now), token);

                // 6. The photo folder is deleted by the durable retrier; the purge tombstone tells the AI service. Both are written by the same save.
                if (!await db.PhotoFolderErasures.AnyAsync(erasure => erasure.ListingId == listingId, token))
                {
                    db.PhotoFolderErasures.Add(new PhotoFolderErasure(listingId, now));
                }

                outbox.AddListingPurged(listingId, now);

                await unitOfWork.SaveChangesAsync(token);
                outcome = PurgeOutcome.Purged;
                return true;
            },
            cancellationToken);

        return new ListingPurgeResult(outcome, orphans);
    }

    /// <summary>The creation-ledger rows older than the keep time.</summary>
    internal IQueryable<Main.Domain.Listings.ListingCreation> ExpiredCreations(DateTimeOffset olderThan) =>
        db.ListingCreations.Where(creation => creation.CreatedAt < olderThan);

    /// <summary>The attachment rows that name the listing in other people's contact requests.</summary>
    internal IQueryable<Main.Domain.ContactRequests.ContactRequestListing> AttachmentsNaming(Guid listingId) =>
        db.Set<Main.Domain.ContactRequests.ContactRequestListing>().Where(attachment => attachment.ListingId == listingId);

    /// <summary>The reports of the listing that still carry a comment.</summary>
    internal IQueryable<ListingReport> CommentedReportsOf(Guid listingId) =>
        db.ListingReports.Where(report => report.ListingId == listingId && report.Comment != null);

    /// <summary>The unresolved reports of the listing.</summary>
    internal IQueryable<ListingReport> OpenReportsOf(Guid listingId) =>
        db.ListingReports.Where(report => report.ListingId == listingId && report.ResolvedAt == null);

    /// <summary>The soft-deleted listing itself (the delete statement of the purge: the deletion flag is part of the predicate).</summary>
    internal IQueryable<Main.Domain.Listings.Listing> DeletedListing(Guid listingId) =>
        db.Listings.Where(listing => listing.Id == listingId && listing.IsDeleted);

    /// <summary>The soft-deleted listings, oldest deletion first (served by the filtered index <c>IX_Listings_PurgeQueue</c>).</summary>
    internal IQueryable<PurgeCandidate> Queue(int max) =>
        db.Listings.AsNoTracking()
            .Where(listing => listing.IsDeleted)
            .OrderBy(listing => listing.DeletedAt)
            .Take(max)
            .Select(listing => new PurgeCandidate(listing.Id, listing.DeletedAt ?? listing.UpdatedAt));

    /// <summary>The count and the oldest deletion time of the queue.</summary>
    internal IQueryable<BacklogRow> Backlog() =>
        db.Listings.AsNoTracking()
            .Where(listing => listing.IsDeleted)
            .GroupBy(_ => 1)
            .Select(group => new BacklogRow(group.Count(), group.Min(listing => listing.DeletedAt)));

    /// <summary>Locks the listing row for update and returns its deletion flag; no row means an empty result. The id is a parameter (interpolation is parameterised).</summary>
    internal IQueryable<bool> LockRow(Guid listingId) =>
        db.Database.SqlQuery<bool>($"SELECT [IsDeleted] AS [Value] FROM [main].[Listings] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {listingId}");

    /// <summary>The contact requests whose target is the listing (attachments and their unsent e-mails cascade).</summary>
    internal IQueryable<Main.Domain.ContactRequests.ContactRequest> RequestsAbout(Guid listingId) =>
        db.ContactRequests.Where(request => request.TargetListingId == listingId);

    /// <summary>The requesters of requests about the listing whose "not accepted" e-mail is still waiting in the outbox.</summary>
    internal IQueryable<Guid> RequestersWithUnsentNotAccepted(Guid listingId) =>
        db.ContactRequests.AsNoTracking()
            .Where(request => request.TargetListingId == listingId
                && db.EmailOutbox.Any(mail => mail.ContactRequestId == request.Id
                    && mail.Kind == EmailKind.ContactNotAccepted
                    && mail.RecipientUserId == request.RequesterId
                    && mail.FailedAt == null))
            .Select(request => request.RequesterId)
            .Distinct();

    /// <summary>The reports whose listing no longer exists (an anti-join on the primary key).</summary>
    internal IQueryable<ListingReport> OrphanReports() =>
        db.ListingReports.Where(report => !db.Listings.Any(listing => listing.Id == report.ListingId));

    private static void ClearComment(Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<ListingReport> setters) =>
        setters.SetProperty(report => report.Comment, (string?)null);

    private static Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<ListingReport>> ResolveAsListingDeleted(DateTimeOffset now) =>
        setters => setters
            .SetProperty(report => report.ResolvedAt, (DateTimeOffset?)now)
            .SetProperty(report => report.Resolution, (ReportResolution?)ReportResolution.ListingDeleted);

    /// <summary>The queue size as the database answers it.</summary>
    internal sealed record BacklogRow(int Count, DateTimeOffset? Oldest);
}
