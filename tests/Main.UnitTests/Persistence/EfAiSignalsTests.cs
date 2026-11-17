using System.Text.RegularExpressions;
using Main.Infrastructure.Persistence;

namespace Main.UnitTests.Persistence;

/// <summary>The signal upsert statement is a constant with parameters only (decision D3).</summary>
public sealed partial class EfAiSignalsTests
{
    [GeneratedRegex(@"@\w+")]
    private static partial Regex Parameter();

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S2")]
    public void UpsertSql_IsTheExpectedConstant()
    {
        const string expected =
            "MERGE [main].[ListingAiSignals] WITH (HOLDLOCK) AS t USING (SELECT @listingId AS ListingId) AS s ON t.ListingId = s.ListingId " +
            "WHEN MATCHED THEN UPDATE SET SignalledAt = @now WHEN NOT MATCHED THEN INSERT (ListingId, SignalledAt) VALUES (@listingId, @now);";

        Regex.Replace(EfAiSignals.UpsertSql, @"\s+", " ").ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S2")]
    public void UpsertSql_HasNoInterpolationAndOnlyTwoParameters()
    {
        EfAiSignals.UpsertSql.ShouldNotContain("{");
        EfAiSignals.UpsertSql.ShouldNotContain("'");
        Parameter().Matches(EfAiSignals.UpsertSql).Select(m => m.Value).Distinct().ShouldBe(["@listingId", "@now"], ignoreOrder: true);
    }
}
