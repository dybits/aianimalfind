using Main.Application.Abstractions;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// The read side of moderation: <c>AsNoTracking</c> projections. The query builders are internal so that unit tests can translate them
/// to SQL text (never executed) and pin the ordering, the filters and the paging.
/// </summary>
internal sealed class EfModerationQueries(MainDbContext db) : IModerationQueries
{
    public async Task<ModerationQueuePage> GetQueueAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var total = await ReportedListings().CountAsync(cancellationToken);
        if (total == 0)
        {
            return new ModerationQueuePage([], 0);
        }

        var rows = await QueueRows(page, pageSize).ToListAsync(cancellationToken);
        var ids = rows.Select(row => row.ListingId).ToList();
        var reasons = (await ReasonCounts(ids).ToListAsync(cancellationToken))
            .GroupBy(entry => entry.ListingId)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(entry => entry.Count).ThenBy(entry => entry.Reason).Select(entry => new ReasonCount(entry.Reason, entry.Count)).ToList());

        var items = rows
            .Select(row => new ModerationQueueRow(
                row.ListingId,
                row.Title,
                row.Type,
                row.Species,
                row.Status,
                row.OpenReportCount,
                row.OldestOpenReportAt ?? default,
                reasons.TryGetValue(row.ListingId, out var found) ? found : []))
            .ToList();

        return new ModerationQueuePage(items, total);
    }

    public async Task<IReadOnlyList<StaffReportRow>> GetReportsAsync(Guid listingId, CancellationToken cancellationToken) =>
        await ReportRows(listingId).Take(StaffListLimits.Max).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AuditRow>> GetAuditAsync(Guid listingId, CancellationToken cancellationToken) =>
        await AuditRows(listingId).Take(StaffListLimits.Max).ToListAsync(cancellationToken);

    public async Task<StaffListTotals> GetTotalsAsync(Guid listingId, CancellationToken cancellationToken) =>
        new(
            await db.ListingReports.AsNoTracking().CountAsync(report => report.ListingId == listingId, cancellationToken),
            await db.ModerationActions.AsNoTracking().CountAsync(action => action.ListingId == listingId, cancellationToken));

    /// <summary>The listings (not deleted) that have at least one unresolved report.</summary>
    internal IQueryable<Listing> ReportedListings() =>
        db.Listings
            .AsNoTracking()
            .Where(listing => !listing.IsDeleted && db.ListingReports.Any(report => report.ListingId == listing.Id && report.ResolvedAt == null));

    /// <summary>
    /// One page of the queue: most unresolved reports first, then the oldest unresolved report, then the id so that paging is stable.
    /// </summary>
    internal IQueryable<QueueProjection> QueueRows(int page, int pageSize) =>
        ReportedListings()
            .Select(listing => new
            {
                listing.Id,
                listing.Title,
                listing.Type,
                listing.Species,
                listing.Status,
                Count = db.ListingReports.Count(report => report.ListingId == listing.Id && report.ResolvedAt == null),
                Oldest = db.ListingReports.Where(report => report.ListingId == listing.Id && report.ResolvedAt == null).Min(report => (DateTimeOffset?)report.CreatedAt),
            })
            .OrderByDescending(row => row.Count)
            .ThenBy(row => row.Oldest)
            .ThenBy(row => row.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(row => new QueueProjection(row.Id, row.Title, row.Type, row.Species, row.Status, row.Count, row.Oldest));

    /// <summary>How many unresolved reports of the given listings gave each reason.</summary>
    internal IQueryable<ReasonProjection> ReasonCounts(IReadOnlyList<Guid> listingIds) =>
        db.ListingReports
            .AsNoTracking()
            .Where(report => listingIds.Contains(report.ListingId) && report.ResolvedAt == null)
            .GroupBy(report => new { report.ListingId, report.Reason })
            .Select(group => new ReasonProjection(group.Key.ListingId, group.Key.Reason, group.Count()));

    /// <summary>Every report of a listing, newest first, with the reporter's email from the author snapshot (staff only).</summary>
    internal IQueryable<StaffReportRow> ReportRows(Guid listingId) =>
        db.ListingReports
            .AsNoTracking()
            .Where(report => report.ListingId == listingId)
            .OrderByDescending(report => report.CreatedAt)
            .ThenBy(report => report.Id)
            .Select(report => new StaffReportRow(
                report.Id,
                report.Reason,
                report.Comment,
                db.Authors.Where(author => author.UserId == report.ReporterId).Select(author => author.Email).FirstOrDefault(),
                report.CreatedAt,
                report.ResolvedAt,
                report.Resolution));

    /// <summary>The audit trail of a listing, newest first.</summary>
    internal IQueryable<AuditRow> AuditRows(Guid listingId) =>
        db.ModerationActions
            .AsNoTracking()
            .Where(action => action.ListingId == listingId)
            .OrderByDescending(action => action.OccurredAt)
            .ThenBy(action => action.Id)
            .Select(action => new AuditRow(action.Action, action.Reason, action.ActorEmail, action.OccurredAt, action.ResultingStatus, action.ActiveLimitApplied));

    /// <summary>A queue line before the reasons are attached.</summary>
    internal sealed record QueueProjection(
        Guid ListingId,
        string Title,
        ListingType Type,
        Species Species,
        ListingStatus Status,
        int OpenReportCount,
        DateTimeOffset? OldestOpenReportAt);

    /// <summary>The number of unresolved reports of one listing that gave one reason.</summary>
    internal sealed record ReasonProjection(Guid ListingId, ReportReason Reason, int Count);
}
