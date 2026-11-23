using Main.Application.Listings.Matches;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// The dismissals of counterparts (<c>main.MatchDismissals</c>). The insert is one constant <c>MERGE ... WITH (HOLDLOCK)</c> statement (idempotent,
/// safe for two requests at once); the delete is idempotent by nature. Constant SQL, parameters only.
/// </summary>
internal sealed class EfMatchDismissals(MainDbContext db) : IMatchDismissals
{
    /// <summary>The statement; pinned by a unit test.</summary>
    internal const string AddSql =
        "MERGE [main].[MatchDismissals] WITH (HOLDLOCK) AS t " +
        "USING (SELECT @listingId AS ListingId, @counterpartId AS CounterpartListingId) AS s " +
        "ON t.ListingId = s.ListingId AND t.CounterpartListingId = s.CounterpartListingId " +
        "WHEN NOT MATCHED THEN INSERT (ListingId, CounterpartListingId, DismissedAt) VALUES (@listingId, @counterpartId, @now);";

    public Task AddAsync(Guid listingId, Guid counterpartListingId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync(
            AddSql,
            [new SqlParameter("@listingId", listingId), new SqlParameter("@counterpartId", counterpartListingId), new SqlParameter("@now", now)],
            cancellationToken);

    public Task RemoveAsync(Guid listingId, Guid counterpartListingId, CancellationToken cancellationToken) =>
        db.MatchDismissals
            .Where(d => d.ListingId == listingId && d.CounterpartListingId == counterpartListingId)
            .ExecuteDeleteAsync(cancellationToken);

    public async Task<IReadOnlySet<Guid>> GetDismissedAsync(Guid listingId, IReadOnlyCollection<Guid> counterpartIds, CancellationToken cancellationToken)
    {
        if (counterpartIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var ids = counterpartIds.ToList();
        var found = await DismissedQuery(listingId, ids).ToListAsync(cancellationToken);
        return found.ToHashSet();
    }

    internal IQueryable<Guid> DismissedQuery(Guid listingId, List<Guid> counterpartIds) =>
        db.MatchDismissals.AsNoTracking()
            .Where(d => d.ListingId == listingId && counterpartIds.Contains(d.CounterpartListingId))
            .Select(d => d.CounterpartListingId);
}
