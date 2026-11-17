using Main.Application.Listings.ChipMatching;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// Moves the signal version of a listing (<c>main.ListingAiSignals</c>). One constant <c>MERGE ... WITH (HOLDLOCK)</c> statement run inside the
/// open transaction: two fan-outs for the same counterpart in parallel cannot both insert (no key violation that the retry strategy would not
/// treat as transient). A <c>rowversion</c> moves on every update of the row, also when the value is unchanged.
/// </summary>
internal sealed class EfAiSignals(MainDbContext db) : IAiSignals
{
    /// <summary>The statement; pinned by a unit test. Parameters only.</summary>
    internal const string UpsertSql =
        "MERGE [main].[ListingAiSignals] WITH (HOLDLOCK) AS t " +
        "USING (SELECT @listingId AS ListingId) AS s ON t.ListingId = s.ListingId " +
        "WHEN MATCHED THEN UPDATE SET SignalledAt = @now " +
        "WHEN NOT MATCHED THEN INSERT (ListingId, SignalledAt) VALUES (@listingId, @now);";

    public Task BumpAsync(Guid listingId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync(
            UpsertSql,
            [new SqlParameter("@listingId", listingId), new SqlParameter("@now", now)],
            cancellationToken);
}
