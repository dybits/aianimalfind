using Main.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Main.UnitTests.Persistence;

/// <summary>The operations of the <c>InitialMainSchema</c> migration, read without a database.</summary>
public sealed class InitialMainSchemaMigrationTests
{
    private static readonly string[] _publicCreatedAtIncludes = ["Type", "Species", "OccurredOn", "AreaText", "Title", "SightingOnly"];
    private static readonly string[] _authorIndexIncludes = ["Status", "IsDeleted"];

    private readonly InitialMainSchema _migration = new();

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public void Migration_Id_EndsWithTheAgreedName()
    {
        var attribute = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(InitialMainSchema), typeof(MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_InitialMainSchema");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public void Up_CreatesTheSchemaAndTheFourTables()
    {
        _migration.UpOperations.OfType<EnsureSchemaOperation>().Single().Name.ShouldBe("main");
        var tables = _migration.UpOperations.OfType<CreateTableOperation>().ToList();

        tables.Select(table => table.Name).ShouldBe(["Authors", "OutboxMessages", "Listings", "ListingPhotos"]);
        tables.ShouldAllBe(table => table.Schema == "main");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public void Up_Listings_HasEveryColumnOfTheDataModelAndTheCheckConstraints()
    {
        var listings = _migration.UpOperations.OfType<CreateTableOperation>().Single(table => table.Name == "Listings");

        listings.Columns.Select(column => column.Name).ShouldBe(
            [
                "Id", "AuthorId", "Type", "Species", "Status", "IsDeleted", "DeletedAt", "Title", "AreaText", "Location", "PublicLocation",
                "RadiusMetres", "OccurredOn", "Description", "Breed", "Colour", "Size", "Collar", "ChipNumber", "SightingOnly", "ShowEmail",
                "ContactPhone", "CloseReason", "ClosedAt", "RemovalReason", "RemovedAt", "CreatedAt", "UpdatedAt", "Version",
            ]);
        listings.Columns.Single(column => column.Name == "Location").ColumnType.ShouldBe("geography");
        listings.Columns.Single(column => column.Name == "Version").IsRowVersion.ShouldBeTrue();
        listings.CheckConstraints.Count.ShouldBe(9);
        listings.ForeignKeys.Single().PrincipalTable.ShouldBe("Authors");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public void Up_CreatesTheIndexesWithTheirFiltersAndIncludes()
    {
        var indexes = _migration.UpOperations.OfType<CreateIndexOperation>().ToDictionary(index => index.Name);

        indexes.Keys.ShouldBe(
            [
                "IX_ListingPhotos_ListingId_Position", "IX_Listings_AuthorId_CreatedAt", "IX_Listings_Public_CreatedAt",
                "IX_Listings_Public_Type_Species_OccurredOn", "IX_OutboxMessages_Pending", "UX_OutboxMessages_MessageId",
            ],
            ignoreOrder: true);
        indexes["IX_ListingPhotos_ListingId_Position"].IsUnique.ShouldBeTrue();
        indexes["UX_OutboxMessages_MessageId"].IsUnique.ShouldBeTrue();
        indexes["IX_Listings_Public_CreatedAt"].Filter.ShouldBe("[Status] = 1 AND [IsDeleted] = 0");
        indexes["IX_Listings_Public_CreatedAt"].IsDescending.ShouldBe([true, false]);
        indexes["IX_Listings_Public_CreatedAt"]["SqlServer:Include"].ShouldBe(_publicCreatedAtIncludes);
        indexes["IX_Listings_Public_Type_Species_OccurredOn"].Filter.ShouldBe("[Status] = 1 AND [IsDeleted] = 0");
        indexes["IX_Listings_AuthorId_CreatedAt"]["SqlServer:Include"].ShouldBe(_authorIndexIncludes);
        indexes["IX_OutboxMessages_Pending"].Filter.ShouldBe("[DispatchedAt] IS NULL");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public void Up_EndsWithTheSpatialIndexOnThePublicPointOnly()
    {
        var last = _migration.UpOperations[^1].ShouldBeOfType<SqlOperation>();

        last.Sql.ShouldBe("CREATE SPATIAL INDEX SIX_Listings_PublicLocation ON main.Listings(PublicLocation) USING GEOGRAPHY_AUTO_GRID;");
        _migration.UpOperations.OfType<SqlOperation>().ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public void Down_DropsTheSpatialIndexFirstAndThenEveryTable()
    {
        var first = _migration.DownOperations[0].ShouldBeOfType<SqlOperation>();

        first.Sql.ShouldBe("DROP INDEX SIX_Listings_PublicLocation ON main.Listings;");
        _migration.DownOperations.OfType<DropTableOperation>().Select(drop => drop.Name)
            .ShouldBe(["ListingPhotos", "OutboxMessages", "Listings", "Authors"]);
        _migration.DownOperations.Count.ShouldBe(5);
    }
}
