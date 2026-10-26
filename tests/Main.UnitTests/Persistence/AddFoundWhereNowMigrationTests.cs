using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Main.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace Main.UnitTests.Persistence;

/// <summary>
/// The operations of the <c>AddFoundWhereNow</c> migration (FEAT-008 US-4), read without a database: two nullable columns, the
/// backfill of every non-sighting Found row, the two check constraints, and a symmetrical Down. Applying it is manual check M3.
/// </summary>
public sealed class AddFoundWhereNowMigrationTests
{
    private readonly AddFoundWhereNow _migration = new();

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public void Migration_Id_EndsWithTheAgreedName()
    {
        var attribute = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(AddFoundWhereNow), typeof(MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_AddFoundWhereNow");
        string.CompareOrdinal(attribute.Id, "20261018133832_AddRestoreStatusAndAuditOutcome").ShouldBeGreaterThan(0);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public void Up_IsColumnsThenBackfillThenConstraints_AndNothingElse()
    {
        var operations = _migration.UpOperations;

        operations.Count.ShouldBe(5);
        var whereNow = operations[0].ShouldBeOfType<AddColumnOperation>();
        (whereNow.Name, whereNow.Table, whereNow.Schema, whereNow.ColumnType, whereNow.IsNullable).ShouldBe(("WhereNow", "Listings", "main", "tinyint", true));
        var name = operations[1].ShouldBeOfType<AddColumnOperation>();
        (name.Name, name.ColumnType, name.MaxLength, name.IsNullable).ShouldBe(("WhereNowName", "nvarchar(100)", 100, true));
        operations[2].ShouldBeOfType<SqlOperation>();
        operations[3].ShouldBeOfType<AddCheckConstraintOperation>().Name.ShouldBe("CK_Listings_WhereNow");
        operations[4].ShouldBeOfType<AddCheckConstraintOperation>().Name.ShouldBe("CK_Listings_WhereNowConsistency");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public void Up_Backfill_SetsWithFinderOnEveryNonSightingFoundRow_WithoutAnyStatusOrDeletedFilter()
    {
        var sql = _migration.UpOperations.OfType<SqlOperation>().Single().Sql;

        sql.ShouldBe("UPDATE [main].[Listings] SET [WhereNow] = 1 WHERE [Type] = 2 AND [SightingOnly] = 0 AND [WhereNow] IS NULL;");
        sql.ShouldNotContain("Status");
        sql.ShouldNotContain("IsDeleted");
        ((int)WhereNowKind.WithFinder).ShouldBe(1);
        ((int)ListingType.Found).ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public void Up_Constraints_AreTheOnesOfTheDesign()
    {
        var checks = _migration.UpOperations.OfType<AddCheckConstraintOperation>().ToDictionary(check => check.Name, check => check.Sql);

        checks["CK_Listings_WhereNow"].ShouldBe("[WhereNow] IS NULL OR [WhereNow] IN (1, 2, 3)");
        checks["CK_Listings_WhereNowConsistency"].ShouldBe(
            "([WhereNow] IS NULL AND [WhereNowName] IS NULL AND ([Type] = 1 OR [SightingOnly] = 1)) OR " +
            "([Type] = 2 AND [SightingOnly] = 0 AND (([WhereNow] = 1 AND [WhereNowName] IS NULL) OR " +
            "([WhereNow] IN (2, 3) AND [WhereNowName] IS NOT NULL AND LEN([WhereNowName]) BETWEEN 2 AND 100)))");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public void Up_ConsistencyConstraint_RefusesAShelterOrClinicWithANullName()
    {
        // LEN(NULL) is UNKNOWN, which a CHECK accepts: the NOT NULL test must sit next to it.
        var sql = _migration.UpOperations.OfType<AddCheckConstraintOperation>().Single(check => check.Name == "CK_Listings_WhereNowConsistency").Sql;

        sql.ShouldContain("([WhereNow] IN (2, 3) AND [WhereNowName] IS NOT NULL AND LEN([WhereNowName]) BETWEEN 2 AND 100)");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public void Down_DropsTheConstraintsBeforeTheColumns()
    {
        var operations = _migration.DownOperations;

        operations.Select(operation => operation.GetType()).ShouldBe(
            [typeof(DropCheckConstraintOperation), typeof(DropCheckConstraintOperation), typeof(DropColumnOperation), typeof(DropColumnOperation)]);
        operations.OfType<DropColumnOperation>().Select(drop => drop.Name).ShouldBe(["WhereNow", "WhereNowName"]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public void Model_HasNoPendingChangesAfterTheMigration()
    {
        using var context = new DesignTimeMainDbContextFactory().CreateDbContext([]);

        context.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S2")]
    public void Model_WhereNowColumns_HaveTheDesignedTypesAndTheConstraintMatchesTheMigration()
    {
        using var context = new DesignTimeMainDbContextFactory().CreateDbContext([]);
        var listing = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Listing)).ShouldNotBeNull();

        listing.FindProperty(nameof(Listing.WhereNow)).ShouldNotBeNull().GetColumnType().ShouldBe("tinyint");
        listing.FindProperty(nameof(Listing.WhereNow)).ShouldNotBeNull().IsNullable.ShouldBeTrue();
        var nameProperty = listing.FindProperty(nameof(Listing.WhereNowName)).ShouldNotBeNull();
        (nameProperty.GetMaxLength(), nameProperty.IsNullable).ShouldBe((100, true));
        var consistency = listing.GetCheckConstraints().Single(check => check.Name == "CK_Listings_WhereNowConsistency").Sql;
        consistency.ShouldBe(_migration.UpOperations.OfType<AddCheckConstraintOperation>().Single(check => check.Name == "CK_Listings_WhereNowConsistency").Sql);
    }
}
