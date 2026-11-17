using Main.Application.Listings.Matches;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Persistence;

/// <summary>The "seen" mark of a listing's matches (<c>main.MatchSeen</c>): one constant <c>MERGE ... WITH (HOLDLOCK)</c> statement, idempotent and safe for concurrent calls.</summary>
internal sealed class EfMatchSeen(MainDbContext db) : IMatchSeen
{
    /// <summary>The statement; pinned by a unit test.</summary>
    internal const string UpsertSql =
        "MERGE [main].[MatchSeen] WITH (HOLDLOCK) AS t " +
        "USING (SELECT @listingId AS ListingId) AS s ON t.ListingId = s.ListingId " +
        "WHEN MATCHED THEN UPDATE SET SeenAt = @now " +
        "WHEN NOT MATCHED THEN INSERT (ListingId, SeenAt) VALUES (@listingId, @now);";

    public Task MarkSeenAsync(Guid listingId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync(
            UpsertSql,
            [new SqlParameter("@listingId", listingId), new SqlParameter("@now", now)],
            cancellationToken);
}
