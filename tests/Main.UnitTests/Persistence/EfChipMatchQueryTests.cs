using System.Text.RegularExpressions;
using Main.Application.Listings.ChipMatching;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Main.UnitTests.Persistence;

/// <summary>Pins the SQL shape of the chip queries without a database: the queries are translated to SQL text (never executed).</summary>
public sealed partial class EfChipMatchQueryTests : IDisposable
{
    private static readonly Guid _self = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid _author = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    private EfChipMatchQueries Queries() => new(_db, Options.Create(new ChipMatchingOptions()));

    [GeneratedRegex(@"SELECT .*?\s+FROM \[main\]\.\[Listings\]", RegexOptions.Singleline)]
    private static partial Regex SelectList();

    private static string Select(string sql) => SelectList().Match(sql).Value;

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S3")]
    public void Redirect_SelectsNoChipColumnAndNoExactPoint()
    {
        var sql = Queries().RedirectQuery(ListingType.Lost, _author, "981020000123456", 5).ToQueryString();

        var select = Select(sql);
        select.ShouldNotContain("ChipNumber");
        select.ShouldNotContain("[Location]");
        select.ShouldNotContain("AuthorId");
        select.ShouldContain("[l].[PublicLocation]");
        select.ShouldContain("ChipMatchSince");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S1")]
    public void Redirect_FiltersOppositeActiveNotDeletedOtherAuthor()
    {
        var sql = Queries().RedirectQuery(ListingType.Lost, _author, "981020000123456", 5).ToQueryString();

        sql.ShouldContain("[l].[Type] = @opposite");
        sql.ShouldContain("DECLARE @opposite tinyint = CAST(2 AS tinyint)");
        sql.ShouldContain("[l].[Status] = CAST(1 AS tinyint)");
        sql.ShouldContain("[l].[IsDeleted] = CAST(0 AS bit)");
        sql.ShouldContain("[l].[AuthorId] <> @authorId");
        sql.ShouldContain("ORDER BY [l].[ChipMatchSince] DESC, [l].[Id]");
        sql.ShouldContain("TOP(@p)");
    }

    [Fact]
    [Trait("AC", "FEAT-017/BR-2")]
    public void Redirect_ChipEqualityOnly_NoLikeNoSpeciesNoDate()
    {
        var sql = Queries().RedirectQuery(ListingType.Found, _author, "981020000123456", 5).ToQueryString();

        sql.ShouldContain("[l].[ChipNumber] = @key");
        sql.ShouldNotContain("LIKE");
        sql.ShouldNotContain("[Species] =");
        sql.ShouldNotContain("OccurredOn] ");
        sql.ShouldNotContain("STDistance");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public void Listing_ExcludesDismissedByTheSameListing()
    {
        var sql = Queries().ListingQuery(_self, 5).ToQueryString();

        sql.ShouldContain("NOT EXISTS");
        sql.ShouldContain("[main].[MatchDismissals]");
        sql.ShouldContain("[m].[ListingId] = @selfId");
        sql.ShouldContain("[m].[CounterpartListingId] = [l].[Id]");
        Select(sql).ShouldNotContain("ChipNumber");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void Dismissed_AreTheLiveCounterpartsThatThisListingDismissed_WithPublicColumnsOnly()
    {
        var sql = Queries().DismissedQuery(_self, 50).ToQueryString();

        sql.ShouldContain("[main].[MatchDismissals]");
        sql.ShouldNotContain("NOT EXISTS");
        sql.ShouldContain("EXISTS");
        sql.ShouldContain("[m].[ListingId] = @selfId");
        sql.ShouldContain("[m].[CounterpartListingId] = [l].[Id]");
        sql.ShouldContain("[l].[Status] = CAST(1 AS tinyint)");
        sql.ShouldContain("[l].[IsDeleted] = CAST(0 AS bit)");
        sql.ShouldContain("[AuthorId] <>");
        sql.ShouldContain("[Type] <>");
        sql.ShouldContain("ORDER BY [l].[ChipMatchSince] DESC, [l].[Id]");
        sql.ShouldContain("TOP(@p)");
        var select = Select(sql);
        select.ShouldNotContain("ChipNumber");
        select.ShouldNotContain("[Location]");
        select.ShouldNotContain("AuthorId");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public void Hold_IsAnExistsQuery()
    {
        var sql = Queries().HoldQuery(_self).ToQueryString();

        sql.ShouldContain("SELECT [l].[Id]");
        Select(sql).ShouldNotContain("ChipNumber");
        sql.ShouldContain("LEN(");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S3")]
    public void FanOut_SelectsIdsOnly()
    {
        var sql = Queries().FanOutQuery("981020000123456", ListingType.Found, _author, 21).ToQueryString();

        Select(sql).ShouldContain("[l].[Id]");
        Select(sql).ShouldNotContain("Title");
        Select(sql).ShouldNotContain("ChipNumber");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S3")]
    public void FanOut_ExcludesTheLosersAuthorAndUsesTheCap()
    {
        var sql = Queries().FanOutQuery("981020000123456", ListingType.Found, _author, 21).ToQueryString();

        sql.ShouldContain("[l].[AuthorId] <> @excludeAuthorId");
        sql.ShouldContain("[l].[Status] = CAST(1 AS tinyint)");
        sql.ShouldContain("TOP(@p)");
        sql.ShouldContain("DECLARE @p int = 21");
    }
}
