using System.Text.RegularExpressions;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.UnitTests.Persistence;

/// <summary>The dismissal and seen statements are constants with parameters only (decision D3, same pattern as the signal upsert).</summary>
public sealed partial class EfMatchStatementTests
{
    [GeneratedRegex(@"@\w+")]
    private static partial Regex Parameter();

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public void DismissalSql_IsTheExpectedConstant()
    {
        Regex.Replace(EfMatchDismissals.AddSql, @"\s+", " ").ShouldBe(
            "MERGE [main].[MatchDismissals] WITH (HOLDLOCK) AS t USING (SELECT @listingId AS ListingId, @counterpartId AS CounterpartListingId) AS s " +
            "ON t.ListingId = s.ListingId AND t.CounterpartListingId = s.CounterpartListingId " +
            "WHEN NOT MATCHED THEN INSERT (ListingId, CounterpartListingId, DismissedAt) VALUES (@listingId, @counterpartId, @now);");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-4/S2")]
    public void SeenSql_IsTheExpectedConstant()
    {
        Regex.Replace(EfMatchSeen.UpsertSql, @"\s+", " ").ShouldBe(
            "MERGE [main].[MatchSeen] WITH (HOLDLOCK) AS t USING (SELECT @listingId AS ListingId) AS s ON t.ListingId = s.ListingId " +
            "WHEN MATCHED THEN UPDATE SET SeenAt = @now WHEN NOT MATCHED THEN INSERT (ListingId, SeenAt) VALUES (@listingId, @now);");
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-9/S2")]
    [InlineData("dismissal")]
    [InlineData("seen")]
    public void Statements_HaveNoInterpolationAndOnlyTheirParameters(string which)
    {
        var sql = which == "dismissal" ? EfMatchDismissals.AddSql : EfMatchSeen.UpsertSql;
        var expected = which == "dismissal" ? new[] { "@listingId", "@counterpartId", "@now" } : ["@listingId", "@now"];

        sql.ShouldNotContain("{");
        sql.ShouldNotContain("'");
        Parameter().Matches(sql).Select(m => m.Value).Distinct().ShouldBe(expected, ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public void DismissedQuery_FiltersByListingAndCounterpartsAndSelectsIdsOnly()
    {
        using var db = new DesignTimeMainDbContextFactory().CreateDbContext([]);
        var listing = Guid.NewGuid();

        var sql = new EfMatchDismissals(db).DismissedQuery(listing, [Guid.NewGuid(), Guid.NewGuid()]).ToQueryString();

        sql.ShouldContain("[m].[ListingId] =");
        sql.ShouldContain("[m].[CounterpartListingId] IN (");
        sql.ShouldContain("SELECT [m].[CounterpartListingId]");
    }
}
