using Main.Application.MatchEmails;
using Main.Domain.MatchNotices;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.MatchEmails;

/// <summary>
/// The match-mail ledger over EF Core (FEAT-025). Reads are projections or small tracked sets inside the planner's unit of work; the cap counts use the
/// filtered indexes <c>IX_MatchNotices_Queued</c> and <c>IX_MatchNotices_Pending</c>. Deletes go before a listing or an account disappears and also remove
/// the match mails still waiting in the outbox (the outbox row has a key to the notice). Ids and small codes only.
/// </summary>
internal sealed class EfMatchNoticeStore(MainDbContext db) : IMatchNoticeStore
{
    public Task<MatchNoticeCursor?> GetCursorAsync(CancellationToken cancellationToken) =>
        db.MatchNoticeCursors.AsNoTracking().FirstOrDefaultAsync(cancellationToken);

    public async Task SetCursorAsync(DateTimeOffset watermark, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var cursor = await db.MatchNoticeCursors.FirstOrDefaultAsync(cancellationToken);
        if (cursor is null)
        {
            cursor = MatchNoticeCursor.Start(now);
            db.MatchNoticeCursors.Add(cursor);
        }

        cursor.Advance(watermark);
    }

    public async Task<IReadOnlySet<PairKey>> GetExistingAsync(MatchNoticeSource source, IReadOnlyCollection<PairKey> pairs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pairs);

        if (pairs.Count == 0)
        {
            return new HashSet<PairKey>();
        }

        var listingIds = pairs.Select(pair => pair.ListingId).Distinct().ToList();
        var counterpartIds = pairs.Select(pair => pair.CounterpartListingId).Distinct().ToList();
        var rows = await ExistingQuery(source, listingIds, counterpartIds).ToListAsync(cancellationToken);
        var wanted = pairs.ToHashSet();
        return rows.Select(row => new PairKey(row.ListingId, row.CounterpartListingId)).Where(wanted.Contains).ToHashSet();
    }

    public async Task<IReadOnlyList<MatchNotice>> GetPendingAiForListingAsync(Guid listingId, CancellationToken cancellationToken) =>
        await db.MatchNotices
            .Where(notice => notice.ListingId == listingId && notice.Source == MatchNoticeSource.Ai && notice.State == MatchNoticeState.Pending)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<MatchNotice>> GetPendingAsync(MatchNoticeSource source, int take, CancellationToken cancellationToken) =>
        await PendingQuery(source, take).ToListAsync(cancellationToken);

    public Task<int> CountQueuedAsync(Guid recipientUserId, MatchNoticeSource source, DateTimeOffset since, CancellationToken cancellationToken) =>
        QueuedQuery(recipientUserId, source, since).CountAsync(cancellationToken);

    public async Task<IReadOnlyList<DateTimeOffset>> GetQueuedTimesAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
        await QueuedTimesQuery(since).ToListAsync(cancellationToken);

    public async Task<(int Count, DateTimeOffset? Oldest)> GetPendingSummaryAsync(CancellationToken cancellationToken)
    {
        var row = await db.MatchNotices.AsNoTracking()
            .Where(notice => notice.State == MatchNoticeState.Pending)
            .GroupBy(_ => 1)
            .Select(group => new { Count = group.Count(), Oldest = group.Min(notice => (DateTimeOffset?)notice.DetectedAt) })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null ? (0, null) : (row.Count, row.Oldest);
    }

    public void Add(MatchNotice notice) => db.MatchNotices.Add(notice);

    public async Task<int> DeleteForListingAsync(Guid listingId, CancellationToken cancellationToken)
    {
        await db.EmailOutbox
            .Where(item => item.MatchNoticeId != null && db.MatchNotices.Any(notice => notice.Id == item.MatchNoticeId && (notice.ListingId == listingId || notice.CounterpartListingId == listingId)))
            .ExecuteDeleteAsync(cancellationToken);
        return await db.MatchNotices
            .Where(notice => notice.ListingId == listingId || notice.CounterpartListingId == listingId)
            .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> DeleteForRecipientAsync(Guid recipientUserId, CancellationToken cancellationToken)
    {
        await db.EmailOutbox
            .Where(item => item.MatchNoticeId != null && db.MatchNotices.Any(notice => notice.Id == item.MatchNoticeId && notice.RecipientUserId == recipientUserId))
            .ExecuteDeleteAsync(cancellationToken);
        return await db.MatchNotices.Where(notice => notice.RecipientUserId == recipientUserId).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>The ledger rows of the source for the listing ids on either side (narrowed to the exact pairs in memory).</summary>
    internal IQueryable<EfMatchEligibilityQueries.PairRow> ExistingQuery(MatchNoticeSource source, IReadOnlyCollection<Guid> listingIds, IReadOnlyCollection<Guid> counterpartIds)
    {
        var own = listingIds.ToList();
        var other = counterpartIds.ToList();
        return db.MatchNotices.AsNoTracking()
            .Where(notice => notice.Source == source && own.Contains(notice.ListingId) && other.Contains(notice.CounterpartListingId))
            .Select(notice => new EfMatchEligibilityQueries.PairRow(notice.ListingId, notice.CounterpartListingId));
    }

    /// <summary>The oldest pending notices of a source (the carry-over queue), tracked so the pass can decide them.</summary>
    internal IQueryable<MatchNotice> PendingQuery(MatchNoticeSource source, int take) =>
        db.MatchNotices
            .Where(notice => notice.Source == source && notice.State == MatchNoticeState.Pending)
            .OrderBy(notice => notice.DetectedAt)
            .ThenBy(notice => notice.Id)
            .Take(take);

    /// <summary>The notices a recipient had queued since a time, for one source (the daily cap).</summary>
    internal IQueryable<MatchNotice> QueuedQuery(Guid recipientUserId, MatchNoticeSource source, DateTimeOffset since) =>
        db.MatchNotices.AsNoTracking()
            .Where(notice => notice.RecipientUserId == recipientUserId && notice.Source == source && notice.State == MatchNoticeState.Queued && notice.QueuedAt >= since);

    /// <summary>The times of the notices queued since a time, both sources (the hourly limit).</summary>
    internal IQueryable<DateTimeOffset> QueuedTimesQuery(DateTimeOffset since) =>
        db.MatchNotices.AsNoTracking()
            .Where(notice => notice.State == MatchNoticeState.Queued && notice.QueuedAt >= since)
            .Select(notice => notice.QueuedAt!.Value);
}
