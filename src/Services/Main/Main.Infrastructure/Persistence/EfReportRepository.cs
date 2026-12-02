using Main.Application.Abstractions;
using Main.Domain.Moderation;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Persistence;

internal sealed class EfReportRepository(MainDbContext db) : IReportRepository
{
    public void Add(ListingReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        db.ListingReports.Add(report);
    }

    public async Task<bool> LockActiveListingAsync(Guid listingId, CancellationToken cancellationToken) =>
        (await ListingStatusLock(listingId).ToListAsync(cancellationToken)).Contains(true);

    /// <summary>The row lock and the answer in one statement: 1 for an Active listing that is not deleted, 0 for any other; no row, no result. The id is a parameter.</summary>
    internal IQueryable<bool> ListingStatusLock(Guid listingId) =>
        db.Database.SqlQuery<bool>($"SELECT CAST(CASE WHEN [Status] = 1 AND [IsDeleted] = 0 THEN 1 ELSE 0 END AS bit) AS [Value] FROM [main].[Listings] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {listingId}");

    public Task<bool> ExistsAsync(Guid listingId, Guid reporterId, CancellationToken cancellationToken) =>
        db.ListingReports.AsNoTracking().AnyAsync(report => report.ListingId == listingId && report.ReporterId == reporterId, cancellationToken);

    public async Task<ReporterActivity> GetActivityAsync(Guid reporterId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var recent = await RecentTimes(reporterId, since).ToListAsync(cancellationToken);
        return new ReporterActivity(recent.Count, recent.Count == 0 ? null : recent[0]);
    }

    public async Task<IReadOnlyList<ListingReport>> GetOpenAsync(Guid listingId, CancellationToken cancellationToken) =>
        await OpenReports(listingId).ToListAsync(cancellationToken);

    /// <summary>The creation times of the reports a reporter filed since a moment, oldest first (small: at most the hourly limit).</summary>
    internal IQueryable<DateTimeOffset> RecentTimes(Guid reporterId, DateTimeOffset since) =>
        db.ListingReports
            .AsNoTracking()
            .Where(report => report.ReporterId == reporterId && report.CreatedAt > since)
            .OrderBy(report => report.CreatedAt)
            .Select(report => report.CreatedAt);

    /// <summary>The unresolved reports of a listing (tracked: the action resolves them in its own save).</summary>
    internal IQueryable<ListingReport> OpenReports(Guid listingId) =>
        db.ListingReports.Where(report => report.ListingId == listingId && report.ResolvedAt == null);
}
