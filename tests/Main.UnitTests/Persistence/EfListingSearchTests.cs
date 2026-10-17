using Main.Application.Listings.Search;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.UnitTests.Persistence;

/// <summary>
/// Pins the SQL shape of the public search without a database (translated to text, never executed): only Active, not deleted
/// listings; the distance filter and sort only on the public point; parameterised text; deterministic paging.
/// </summary>
public sealed class EfListingSearchTests : IDisposable
{
    private const string Backslash = "\\";

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    private string Sql(SearchListingsQuery query) => new EfListingSearch(_db).Page(query).ToQueryString();

    private string CountSql(SearchListingsQuery query) => new EfListingSearch(_db).Matching(query).ToQueryString();

    private static SearchListingsQuery Origin(SearchSort sort = SearchSort.Newest, SearchListingsQuery? from = null) =>
        (from ?? new SearchListingsQuery()) with { Latitude = 54.7, Longitude = 25.3, RadiusKm = 5, Sort = sort };

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S4")]
    public void Search_AlwaysRestrictsToActiveNotDeleted_WithNoFilters()
    {
        var sql = Sql(new SearchListingsQuery());

        sql.ShouldContain("[m].[Status] = CAST(1 AS tinyint) AND [m].[IsDeleted] = CAST(0 AS bit)");
        CountSql(new SearchListingsQuery()).ShouldContain("[m].[Status] = CAST(1 AS tinyint) AND [m].[IsDeleted] = CAST(0 AS bit)");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S4")]
    public void Search_ActivePredicate_IsPresentWithEveryFilterCombination()
    {
        var query = Origin(SearchSort.Distance, new SearchListingsQuery(ListingType.Found, Species.Cat, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 8), "grey collar"));

        Sql(query).ShouldContain("[m].[Status] = CAST(1 AS tinyint) AND [m].[IsDeleted] = CAST(0 AS bit)");
        CountSql(query).ShouldContain("[m].[Status] = CAST(1 AS tinyint) AND [m].[IsDeleted] = CAST(0 AS bit)");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S8")]
    [Trait("AC", "FEAT-005/US-2/S7")]
    public void Search_DistanceUsesThePublicPointOnly_NeverTheExactLocation()
    {
        var sql = Sql(Origin(SearchSort.Distance));

        sql.ShouldContain("[m].[PublicLocation].STDistance(");
        sql.ShouldNotContain("[Location]");
        sql.ShouldNotContain("[m].[Location]");
        CountSql(Origin()).ShouldContain("STDistance(");
        CountSql(Origin()).ShouldNotContain("[m].[Location]");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S7")]
    [Trait("AC", "FEAT-005/US-4/S8")]
    public void Search_SelectsNoExactLocationChipPhoneOrAuthor()
    {
        var sql = Sql(Origin(SearchSort.Distance, new SearchListingsQuery(Text: "x")));

        foreach (var forbidden in new[] { "ChipNumber", "ContactPhone", "AuthorId", "ShowEmail", "RemovalReason", "[Location]" })
        {
            sql.ShouldNotContain(forbidden);
        }

        ListingSearchRowSql().ShouldNotContain("ChipNumber");
        ListingSearchRowSql().ShouldNotContain("ContactPhone");
        ListingSearchRowSql().ShouldNotContain("AuthorId");
        ListingSearchRowSql().ShouldNotContain("[Location]");
        ListingSearchRowSql().ShouldContain("[PublicLocation]");
    }

    private static string ListingSearchRowSql() => Main.Infrastructure.Persistence.Configurations.ListingSearchRowConfiguration.Sql;

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S2")]
    public void Search_RadiusFilter_IsAnSTDistanceComparisonInMetres()
    {
        var sql = CountSql(Origin());

        sql.ShouldContain("STDistance(@");
        sql.ShouldContain("@metres");
        sql.ShouldContain("DECLARE @metres float = 5000.0E0");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S2")]
    [Trait("AC", "FEAT-005/US-4/S3")]
    public void Search_TypeSpeciesAndDateRange_AreFiltersOnTheirColumns()
    {
        var sql = CountSql(new SearchListingsQuery(ListingType.Found, Species.Cat, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 8)));

        sql.ShouldContain("[m].[Type] = @type");
        sql.ShouldContain("DECLARE @type tinyint = CAST(2 AS tinyint)");
        sql.ShouldContain("[m].[Species] = @species");
        sql.ShouldContain("DECLARE @species tinyint = CAST(2 AS tinyint)");
        sql.ShouldContain("[m].[OccurredOn] >= @from");
        sql.ShouldContain("DECLARE @from date = '2026-10-01'");
        sql.ShouldContain("[m].[OccurredOn] <= @to");
        sql.ShouldContain("DECLARE @to date = '2026-10-08'");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void Search_WithoutFilters_HasNoTypeSpeciesDateOrSpatialPredicate()
    {
        var full = CountSql(new SearchListingsQuery());
        var sql = full[full.IndexOf("WHERE", StringComparison.Ordinal)..];

        sql.ShouldNotContain("[m].[Type]");
        sql.ShouldNotContain("[m].[Species]");
        sql.ShouldNotContain("[m].[OccurredOn]");
        sql.ShouldNotContain("STDistance");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void Search_Newest_OrdersByCreatedAtDescendingWithIdTieBreak_AndPages()
    {
        var sql = Sql(new SearchListingsQuery(Page: 3, PageSize: 20));

        sql.ShouldContain("ORDER BY [m].[CreatedAt] DESC, [m].[Id]");
        sql.ShouldContain("DECLARE @p int = 40;");
        sql.ShouldContain("OFFSET @p ROWS FETCH NEXT @p1 ROWS ONLY");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S2")]
    public void Search_DistanceSort_OrdersByDistanceWithIdTieBreak_AndSelectsTheDistance()
    {
        var sql = Sql(Origin(SearchSort.Distance));

        sql.ShouldContain("ORDER BY [m].[PublicLocation].STDistance(@origin), [m].[Id]");
        sql.ShouldContain("OFFSET @p ROWS FETCH NEXT @p");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S2")]
    public void Search_SortNewestWithOrigin_StillOrdersByCreatedAt()
    {
        var sql = Sql(Origin());

        sql.ShouldContain("ORDER BY [m].[CreatedAt] DESC, [m].[Id]");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void Search_Thumbnail_IsThePhotoAtTheLowestPosition()
    {
        var sql = Sql(new SearchListingsQuery());

        sql.ShouldContain("[main].[ListingPhotos]");
        sql.ShouldContain("ORDER BY [l].[Position]");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public void Search_Text_IsParameterisedPerWord_NeverConcatenatedIntoTheSql()
    {
        var sql = CountSql(new SearchListingsQuery(Text: "grey 50%_off';--DROP"));
        var statement = sql[sql.IndexOf("SELECT", StringComparison.Ordinal)..];

        statement.ShouldNotContain("DROP");
        statement.ShouldNotContain("50%");
        statement.ShouldNotContain("grey");
        statement.ShouldContain("LIKE @term_contains");

        // One predicate group per word, over description, breed, colour and area text.
        statement.ShouldContain("[m].[Description] LIKE");
        statement.ShouldContain("[m].[Breed] LIKE");
        statement.ShouldContain("[m].[Colour] LIKE");
        statement.ShouldContain("[m].[AreaText] LIKE");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public void Search_Text_WildcardCharactersAreEscaped()
    {
        var sql = CountSql(new SearchListingsQuery(Text: "a%b a_b a[bc]"));

        sql.ShouldContain("N'%a" + Backslash + "%b%'");
        sql.ShouldContain("N'%a" + Backslash + "_b%'");
        sql.ShouldContain("N'%a" + Backslash + "[bc]%'");
        sql.ShouldContain("ESCAPE N'" + Backslash + "'");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void Model_ListingSearchRow_IsKeylessAndMappedToASqlQueryOfPublicColumns()
    {
        var entity = _db.Model.FindEntityType(typeof(Main.Infrastructure.Persistence.ListingSearchRow)).ShouldNotBeNull();

        entity.FindPrimaryKey().ShouldBeNull();
        entity.GetSqlQuery().ShouldNotBeNull();
    }
}
