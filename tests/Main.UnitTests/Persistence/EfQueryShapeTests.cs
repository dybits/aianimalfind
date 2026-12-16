using System.Text.RegularExpressions;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.UnitTests.Persistence;

/// <summary>
/// Pins the SQL shape of the quota and read queries without a database: the queries are translated to SQL text (never executed).
/// The daily window counts soft-deleted rows, the public projection selects no exact location, chip number or phone.
/// </summary>
public sealed partial class EfQueryShapeTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid _listing = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid _photo = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    [GeneratedRegex(@"\[l\]\.\[ChipNumber\]")]
    private static partial Regex ChipColumn();

    private static string WhereClause(string sql) => sql[sql.IndexOf("WHERE", StringComparison.Ordinal)..];

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S7")]
    [Trait("AC", "FEAT-005/US-8/S1")]
    [Trait("AC", "FEAT-028/NFR-Data")]
    public void Window_CountsTheUsersCreationLedgerRowsInTheWindow_SoDeletedListingsStayCounted()
    {
        var sql = new EfQuotaCounter(_db).Window(_user, new DateTimeOffset(2026, 10, 13, 12, 0, 0, TimeSpan.Zero)).ToQueryString();

        sql.ShouldContain("DECLARE @userId uniqueIdentifier = '11111111-1111-1111-1111-111111111111'");
        sql.ShouldContain("[main].[ListingCreations]");
        sql.ShouldNotContain("[main].[Listings]", customMessage: "the listing row may be gone; the ledger outlives it");
        sql.ShouldContain("SELECT COUNT(*), MIN([l0].[CreatedAt])");
        sql.ShouldContain("WHERE [l].[AuthorId] = @userId AND [l].[CreatedAt] > @createdSince");
        sql.ShouldNotContain("IsDeleted", customMessage: "deleted listings count towards the daily cap");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S1")]
    public void ActiveOf_CountsActiveListingsThatAreNotDeleted()
    {
        var sql = new EfQuotaCounter(_db).ActiveOf(_user).ToQueryString();

        sql.ShouldContain("DECLARE @userId uniqueIdentifier = '11111111-1111-1111-1111-111111111111'");
        WhereClause(sql).ShouldBe("WHERE [l].[AuthorId] = @userId AND [l].[Status] = CAST(1 AS tinyint) AND [l].[IsDeleted] = CAST(0 AS bit)");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S7")]
    [Trait("AC", "FEAT-005/BR-4")]
    public void PublicRow_SelectsNoExactLocationNoChipNumberAndNoContact()
    {
        var sql = new EfListingQueries(_db).PublicRow(_listing).ToQueryString();

        sql.ShouldContain("[l].[PublicLocation]");
        sql.ShouldNotContain("[l].[Location]");
        sql.ShouldNotContain("[l].[Version]");
        sql.ShouldNotContain("RemovalReason");

        // The chip number appears only inside "IS NOT NULL": whether it exists, never the value. No contact column exists any more.
        ChipColumn().Count(sql).ShouldBe(1);
        sql.ShouldContain("WHEN [l].[ChipNumber] IS NOT NULL");
        sql.ShouldNotContain("ContactPhone");
        sql.ShouldNotContain("ShowEmail");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S1")]
    public void PublicRow_ReadsOneListingByIdWithItsPhotosInGalleryOrder()
    {
        var sql = new EfListingQueries(_db).PublicRow(_listing).ToQueryString();

        sql.ShouldContain("DECLARE @id uniqueIdentifier = '22222222-2222-2222-2222-222222222222'");
        sql.ShouldContain("WHERE [l].[Id] = @id");
        sql.ShouldContain("LEFT JOIN [main].[ListingPhotos]");
        sql.ShouldContain("ORDER BY [l].[Id], [l0].[Position]");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S1")]
    public void AuthorOnlyRow_IsFilteredByTheAuthorSoAnotherUserGetsNothing()
    {
        var sql = new EfListingQueries(_db).AuthorOnlyRowOf(_listing, _user).ToQueryString();

        sql.ShouldContain("DECLARE @id uniqueIdentifier = '22222222-2222-2222-2222-222222222222'");
        sql.ShouldContain("DECLARE @authorId uniqueIdentifier = '11111111-1111-1111-1111-111111111111'");
        sql.ShouldContain("WHERE [l].[Id] = @id AND [l].[AuthorId] = @authorId");
        sql.ShouldContain("[l].[Location]");
        sql.ShouldContain("[l].[ChipNumber]");
        sql.ShouldContain("[l].[Version]");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public void PhotoAccess_RequiresThePhotoToBelongToTheListing()
    {
        var sql = new EfListingQueries(_db).PhotoAccess(_listing, _photo).ToQueryString();

        sql.ShouldContain("DECLARE @listingId uniqueIdentifier = '22222222-2222-2222-2222-222222222222'");
        sql.ShouldContain("DECLARE @photoId uniqueIdentifier = '33333333-3333-3333-3333-333333333333'");
        sql.ShouldContain("SELECT [l].[AuthorId], [l].[Status], [l].[IsDeleted]");
        sql.ShouldContain("EXISTS");
        sql.ShouldContain("[l0].[Id] = @photoId");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S9")]
    public void MyListingsRows_AreTheUsersNonDeletedListingsActiveFirstThenNewestFirstWithATieBreakAndPaging()
    {
        var sql = new EfListingQueries(_db).MyListingsRows(_user, page: 3, pageSize: 20).ToQueryString();

        sql.ShouldContain("DECLARE @authorId uniqueIdentifier = '11111111-1111-1111-1111-111111111111'");
        sql.ShouldContain("DECLARE @p int = 40;");
        sql.ShouldContain("DECLARE @p2 int = 20;");
        sql.ShouldContain("WHERE [l].[AuthorId] = @authorId AND [l].[IsDeleted] = CAST(0 AS bit)");
        // Active (1) first, then the rest; the flag, not Status itself, so Closed and Removed stay mixed by date.
        System.Text.RegularExpressions.Regex.Replace(sql, @"\s+", " ")
            .ShouldContain("ORDER BY CASE WHEN [l].[Status] <> CAST(1 AS tinyint) THEN 1 ELSE 0 END, [l].[CreatedAt] DESC, [l].[Id] DESC");
        sql.ShouldContain("OFFSET @p ROWS FETCH NEXT @p2 ROWS ONLY");
        sql.ShouldNotContain("[l].[Location]");
        sql.ShouldNotContain("ChipNumber");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S9")]
    public void MyListings_CountQuery_IsTheSameFilterWithoutPaging()
    {
        var sql = new EfListingQueries(_db).MyListings(_user).ToQueryString();

        WhereClause(sql).ShouldBe("WHERE [l].[AuthorId] = @authorId AND [l].[IsDeleted] = CAST(0 AS bit)");
    }
}
