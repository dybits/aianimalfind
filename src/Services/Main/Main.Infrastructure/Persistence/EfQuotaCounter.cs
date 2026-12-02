using Main.Application.Abstractions;
using Main.Domain.Listings;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Persistence;

internal sealed class EfQuotaCounter(MainDbContext db) : IQuotaCounter
{
    public async Task<ListingQuota> GetAsync(Guid userId, DateTimeOffset createdSince, CancellationToken cancellationToken)
    {
        var window = await Window(userId, createdSince).FirstOrDefaultAsync(cancellationToken);
        var active = await ActiveOf(userId).CountAsync(cancellationToken);

        return new ListingQuota(window?.Count ?? 0, window?.Oldest, active);
    }

    /// <summary>
    /// The count and the oldest creation time of the listings the user created since the given time, read from the creation ledger (FEAT-028): deleted
    /// listings stay counted on purpose (deleting for good and re-creating is no way around the daily cap).
    /// </summary>
    internal IQueryable<QuotaWindow> Window(Guid userId, DateTimeOffset createdSince) =>
        db.ListingCreations
            .AsNoTracking()
            .Where(creation => creation.AuthorId == userId && creation.CreatedAt > createdSince)
            .GroupBy(_ => 1)
            .Select(group => new QuotaWindow(group.Count(), group.Min(creation => (DateTimeOffset?)creation.CreatedAt)));

    /// <summary>The user's Active listings that are not deleted.</summary>
    internal IQueryable<Listing> ActiveOf(Guid userId) =>
        db.Listings.AsNoTracking().Where(listing => listing.AuthorId == userId && listing.Status == ListingStatus.Active && !listing.IsDeleted);

    /// <summary>The aggregate of the daily window.</summary>
    internal sealed record QuotaWindow(int Count, DateTimeOffset? Oldest);
}
