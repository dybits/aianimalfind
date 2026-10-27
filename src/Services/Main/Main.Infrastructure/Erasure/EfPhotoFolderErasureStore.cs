using Main.Application.Erasure;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Erasure;

/// <summary>The pending photo-folder rows over EF Core: each call is one short statement outside any unit of work (FEAT-010).</summary>
internal sealed class EfPhotoFolderErasureStore(MainDbContext db) : IPhotoFolderErasureStore
{
    public Task RemoveAsync(Guid listingId, CancellationToken cancellationToken) =>
        db.PhotoFolderErasures.Where(erasure => erasure.ListingId == listingId).ExecuteDeleteAsync(cancellationToken);

    public async Task<IReadOnlyList<PendingPhotoFolder>> GetDueAsync(DateTimeOffset now, int max, CancellationToken cancellationToken) =>
        await Due(now, max).ToListAsync(cancellationToken);

    public Task RecordFailureAsync(Guid listingId, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken) =>
        db.PhotoFolderErasures
            .Where(erasure => erasure.ListingId == listingId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(erasure => erasure.Attempts, erasure => erasure.Attempts + 1)
                    .SetProperty(erasure => erasure.NextAttemptAt, nextAttemptAt),
                cancellationToken);

    public Task<DateTimeOffset?> GetEarliestNextAttemptAsync(CancellationToken cancellationToken) =>
        db.PhotoFolderErasures.AsNoTracking().MinAsync(erasure => (DateTimeOffset?)erasure.NextAttemptAt, cancellationToken);

    public async Task<PendingPhotoFolderSummary> GetSummaryAsync(CancellationToken cancellationToken)
    {
        var row = await db.PhotoFolderErasures
            .AsNoTracking()
            .GroupBy(_ => 1)
            .Select(group => new { Count = group.Count(), Oldest = (DateTimeOffset?)group.Min(erasure => erasure.RequestedAt) })
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? new PendingPhotoFolderSummary(0, null) : new PendingPhotoFolderSummary(row.Count, row.Oldest);
    }

    /// <summary>The rows whose next attempt is due, oldest request first.</summary>
    internal IQueryable<PendingPhotoFolder> Due(DateTimeOffset now, int max) =>
        db.PhotoFolderErasures
            .AsNoTracking()
            .Where(erasure => erasure.NextAttemptAt <= now)
            .OrderBy(erasure => erasure.RequestedAt)
            .ThenBy(erasure => erasure.ListingId)
            .Take(max)
            .Select(erasure => new PendingPhotoFolder(erasure.ListingId, erasure.Attempts, erasure.RequestedAt));
}
