using Main.Application.Listings.Search;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.UnitTests.Persistence;

/// <summary>QA edge cases for the public search (US-4): extreme origins, last page, combined filters, unicode and hostile text.</summary>
public sealed class EfListingSearchEdgeTests : IDisposable
{
    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);
    private readonly SearchListingsValidator _validator = new();

    public void Dispose() => _db.Dispose();

    private string Sql(SearchListingsQuery query) => new EfListingSearch(_db).Page(query).ToQueryString();

    private string CountSql(SearchListingsQuery query) => new EfListingSearch(_db).Matching(query).ToQueryString();

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S2")]
    [InlineData(0.0, 180.0)]
    [InlineData(0.0, -180.0)]
    [InlineData(90.0, 0.0)]
    [InlineData(-90.0, 0.0)]
    [InlineData(90.0, 180.0)]
    public void Origin_AtAntimeridianAndPoles_IsValidAndTranslatesToAPublicPointDistance(double lat, double lon)
    {
        var query = new SearchListingsQuery(Latitude: lat, Longitude: lon, RadiusKm: 100, Sort: SearchSort.Distance);

        _validator.Validate(query).IsValid.ShouldBeTrue();
        var sql = Sql(query);
        sql.ShouldContain("[m].[PublicLocation].STDistance(");
        sql.ShouldContain("DECLARE @metres float = 100000");
        sql.ShouldNotContain("[m].[Location]");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S2")]
    public void Radius_MinimumOneKm_IsOneThousandMetres()
    {
        CountSql(new SearchListingsQuery(Latitude: 54.7, Longitude: 25.3, RadiusKm: 1)).ShouldContain("DECLARE @metres float = 1000");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void LastAllowedPage_OffsetsBy4950_AndMaxPageSizeFetches50()
    {
        var sql = Sql(new SearchListingsQuery(Page: 100, PageSize: 50));

        sql.ShouldContain("DECLARE @p int = 4950;");
        sql.ShouldContain("DECLARE @p1 int = 50;");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void PageSizeOne_FirstPage_OffsetsByZero()
    {
        var sql = Sql(new SearchListingsQuery(PageSize: 1));

        sql.ShouldContain("DECLARE @p int = 0;");
        sql.ShouldContain("DECLARE @p1 int = 1;");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S3")]
    public void DateRange_OneSided_AddsOnlyThatBound_AndSameDayIsInclusiveOnBothEnds()
    {
        var day = new DateOnly(2026, 2, 28);
        var fromOnly = CountSql(new SearchListingsQuery(From: day));
        var toOnly = CountSql(new SearchListingsQuery(To: day));
        var same = CountSql(new SearchListingsQuery(From: day, To: day));

        fromOnly.ShouldContain("[m].[OccurredOn] >= @from");
        fromOnly.ShouldNotContain("[m].[OccurredOn] <= ");
        toOnly.ShouldContain("[m].[OccurredOn] <= @to");
        toOnly.ShouldNotContain("[m].[OccurredOn] >= ");
        same.ShouldContain(">= @from");
        same.ShouldContain("<= @to");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S4")]
    public void Search_NeverFiltersOrSelectsStatusOtherThanActive_EvenWhenTypeIsRequested()
    {
        var sql = Sql(new SearchListingsQuery(ListingType.Lost, Species.Dog));

        sql.ShouldContain("[m].[Status] = CAST(1 AS tinyint)");
        sql.ShouldNotContain("[m].[Status] IN");
        sql.ShouldNotContain("[m].[Status] <>");
        sql.ShouldNotContain("OR [m].[IsDeleted]");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S8")]
    public void Search_OutputColumns_ExcludeEveryPrivateColumn()
    {
        var sql = Sql(new SearchListingsQuery(Latitude: 54.7, Longitude: 25.3, RadiusKm: 5, Sort: SearchSort.Distance));
        var select = sql[..sql.IndexOf("FROM", StringComparison.Ordinal)];

        foreach (var forbidden in new[] { "ChipNumber", "Chip", "ContactPhone", "ShowEmail", "ShowPhone", "AuthorId", "[Location]", "Latitude", "Longitude", "Description" })
        {
            select.ShouldNotContain(forbidden);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public void Text_HostileAndUnicodeWords_AreParametersOnly()
    {
        var sql = CountSql(new SearchListingsQuery(Text: "Żółty \\ ' kot‮ 猫"));
        var statement = sql[sql.IndexOf("SELECT", StringComparison.Ordinal)..];

        statement.ShouldNotContain("Żółty");
        statement.ShouldNotContain("猫");
        statement.ShouldContain("LIKE @term_contains");
        sql.ShouldContain("\\\\");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public void Text_WhitespaceOnly_AddsNoTextPredicate()
    {
        CountSql(new SearchListingsQuery(Text: " \t \n ")).ShouldNotContain("LIKE");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public void Text_SurrogatePairsCountAsTwoUnits_SoFiftyOneEmojiAreTooLong()
    {
        // Documents the limit as UTF-16 code units: 50 emoji = 100 (valid), 51 emoji = 102 (rejected with a code, no echo).
        _validator.Validate(new SearchListingsQuery(Text: string.Concat(Enumerable.Repeat("🐈", 50)))).IsValid.ShouldBeTrue();
        _validator.Validate(new SearchListingsQuery(Text: string.Concat(Enumerable.Repeat("🐈", 51)))).Errors.Single().ErrorMessage.ShouldBe("q.too-long");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public void Validator_ReportsEveryBrokenFieldAtOnce_WithCodesOnly()
    {
        var result = _validator.Validate(new SearchListingsQuery(From: new DateOnly(2026, 10, 9), To: new DateOnly(2026, 10, 1), Latitude: 91, Longitude: 181, RadiusKm: 101, PageSize: 500, Page: 0));

        result.Errors.Select(e => e.ErrorMessage).ShouldBe(
            ["to.before-from", "lat.out-of-range", "lon.out-of-range", "radiusKm.out-of-range", "page.out-of-range", "pageSize.out-of-range"],
            ignoreOrder: true);
    }
}
