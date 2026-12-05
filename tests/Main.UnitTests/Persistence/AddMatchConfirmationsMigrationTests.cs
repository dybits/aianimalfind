using Main.Domain.Matching;
using Main.Infrastructure.Persistence;
using Main.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Main.UnitTests.Persistence;

/// <summary>The <c>AddMatchConfirmations</c> migration and the model it matches (FEAT-029 T2), read without a database.</summary>
public sealed class AddMatchConfirmationsMigrationTests : IDisposable
{
    private readonly AddMatchConfirmations _migration = new();
    private readonly MainDbContext _context = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _context.Dispose();

    private IEntityType Entity() => _context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(MatchConfirmation)).ShouldNotBeNull();

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Migrations")]
    public void Migration_Id_EndsWithAddMatchConfirmations()
    {
        var attribute = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(AddMatchConfirmations), typeof(MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_AddMatchConfirmations");
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Migrations")]
    public void Up_OnlyCreatesTheTableAndItsIndex_NothingIsDroppedOrChanged()
    {
        var ops = _migration.UpOperations;

        ops.OfType<DropColumnOperation>().ShouldBeEmpty();
        ops.OfType<DropTableOperation>().ShouldBeEmpty();
        ops.OfType<DropIndexOperation>().ShouldBeEmpty();
        ops.OfType<SqlOperation>().ShouldBeEmpty();
        ops.Select(o => o.GetType()).Distinct().ShouldBe([typeof(CreateTableOperation), typeof(CreateIndexOperation)], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Migrations")]
    public void Up_Table_HasTheKeyConstraintsAndOneForeignKey()
    {
        var table = _migration.UpOperations.OfType<CreateTableOperation>().Single();

        table.Schema.ShouldBe("main");
        table.Name.ShouldBe("MatchConfirmations");
        table.PrimaryKey!.Columns.ShouldBe(["ListingId", "CounterpartListingId"]);
        table.ForeignKeys.Count.ShouldBe(1);
        table.ForeignKeys[0].Columns.ShouldBe(["ListingId"]);
        table.ForeignKeys[0].OnDelete.ShouldBe(ReferentialAction.NoAction);
        table.CheckConstraints.Select(c => (c.Name, c.Sql)).ShouldBe(
            [("CK_MatchConfirmations_Kind", "[MatchKind] IN (1, 2)"), ("CK_MatchConfirmations_Pair", "[ListingId] <> [CounterpartListingId]")],
            ignoreOrder: true);
        _migration.UpOperations.OfType<CreateIndexOperation>().Single().Name.ShouldBe("IX_MatchConfirmations_CounterpartListingId");
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Migrations")]
    public void Down_DropsTheTableOnly()
    {
        var down = _migration.DownOperations;

        down.Count.ShouldBe(1);
        down.OfType<DropTableOperation>().Single().Name.ShouldBe("MatchConfirmations");
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Data")]
    public void Model_Entity_HasTheCompositeKeyIndexChecksAndNoCounterpartKey()
    {
        var entity = Entity();

        entity.GetTableName().ShouldBe("MatchConfirmations");
        entity.GetSchema().ShouldBe("main");
        entity.FindPrimaryKey().ShouldNotBeNull().Properties.Select(p => p.Name).ShouldBe([nameof(MatchConfirmation.ListingId), nameof(MatchConfirmation.CounterpartListingId)]);
        entity.GetForeignKeys().Single().Properties.Select(p => p.Name).ShouldBe([nameof(MatchConfirmation.ListingId)]);
        entity.GetForeignKeys().Single().DeleteBehavior.ShouldBe(DeleteBehavior.NoAction);
        entity.GetIndexes().Select(i => i.GetDatabaseName()).ShouldContain("IX_MatchConfirmations_CounterpartListingId");
        entity.GetCheckConstraints().ToDictionary(c => c.Name!, c => c.Sql).ShouldBe(new Dictionary<string, string>
        {
            ["CK_MatchConfirmations_Kind"] = "[MatchKind] IN (1, 2)",
            ["CK_MatchConfirmations_Pair"] = "[ListingId] <> [CounterpartListingId]",
        });
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Data")]
    public void Model_HasNoPendingChanges_AgainstTheMigration() =>
        _context.Database.HasPendingModelChanges().ShouldBeFalse();
}
