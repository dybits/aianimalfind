using Main.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Main.UnitTests.Persistence;

/// <summary>The operations of the <c>ChipMatching</c> migration, read without a database.</summary>
public sealed class ChipMatchingMigrationTests
{
    private readonly ChipMatching _migration = new();

    [Fact]
    [Trait("AC", "FEAT-017/NFR-Migrations")]
    public void Migration_Id_EndsWithChipMatching()
    {
        var attribute = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(ChipMatching), typeof(MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_ChipMatching");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S6")]
    public void Up_UpperCasesThenClearsDeletedThenAddsColumnThenBackfills()
    {
        var ops = _migration.UpOperations.ToList();
        var sql = ops.OfType<SqlOperation>().ToList();
        var addColumn = ops.OfType<AddColumnOperation>().Single(o => o.Name == "ChipMatchSince");

        sql.Count.ShouldBe(3);
        sql[0].Sql.ShouldContain("UPPER(REPLACE(REPLACE([ChipNumber]");
        sql[1].Sql.ShouldContain("SET [ChipNumber] = NULL WHERE [IsDeleted] = 1");
        sql[2].Sql.ShouldContain("SET [ChipMatchSince] = SYSUTCDATETIME()");
        ops.IndexOf(sql[0]).ShouldBeLessThan(ops.IndexOf(sql[1]));
        ops.IndexOf(sql[1]).ShouldBeLessThan(ops.IndexOf(addColumn));
        ops.IndexOf(addColumn).ShouldBeLessThan(ops.IndexOf(sql[2]));
    }

    [Fact]
    [Trait("AC", "FEAT-017/NFR-Migrations")]
    public void Up_HasNoDropOperationAndNoDeleteStatement()
    {
        _migration.UpOperations.OfType<DropColumnOperation>().ShouldBeEmpty();
        _migration.UpOperations.OfType<DropTableOperation>().ShouldBeEmpty();
        _migration.UpOperations.OfType<DropIndexOperation>().ShouldBeEmpty();
        _migration.UpOperations.OfType<SqlOperation>().ShouldAllBe(o => !o.Sql.Contains("DELETE FROM", StringComparison.OrdinalIgnoreCase) && !o.Sql.Contains("DROP ", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-017/NFR-Migrations")]
    public void Up_CreatesTheThreeTablesWithTheirConstraints()
    {
        var tables = _migration.UpOperations.OfType<CreateTableOperation>().ToList();

        tables.Select(t => t.Name).ShouldBe(["ListingAiSignals", "MatchDismissals", "MatchSeen"]);
        tables.ShouldAllBe(t => t.Schema == "main");
        tables.ShouldAllBe(t => t.ForeignKeys.Count == 1 && t.ForeignKeys[0].OnDelete == ReferentialAction.NoAction);
        tables.Single(t => t.Name == "ListingAiSignals").Columns.Single(c => c.Name == "Version").IsRowVersion.ShouldBeTrue();
        tables.Single(t => t.Name == "MatchDismissals").PrimaryKey!.Columns.ShouldBe(["ListingId", "CounterpartListingId"]);
        _migration.UpOperations.OfType<AddCheckConstraintOperation>().Single().Name.ShouldBe("CK_Listings_ChipMatchSince");
        _migration.UpOperations.OfType<CreateIndexOperation>().Select(i => i.Name).ShouldBe(["IX_Listings_ChipMatch", "IX_MatchDismissals_CounterpartListingId"]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/NFR-Migrations")]
    public void Down_DropsOnlyTheNewObjects()
    {
        var down = _migration.DownOperations;

        down.OfType<DropTableOperation>().Select(o => o.Name).ShouldBe(["ListingAiSignals", "MatchDismissals", "MatchSeen"], ignoreOrder: true);
        down.OfType<DropColumnOperation>().Single().Name.ShouldBe("ChipMatchSince");
        down.OfType<DropIndexOperation>().Single().Name.ShouldBe("IX_Listings_ChipMatch");
        down.OfType<DropCheckConstraintOperation>().Single().Name.ShouldBe("CK_Listings_ChipMatchSince");
    }
}
