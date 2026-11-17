using AiAnalysis.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace AiAnalysis.UnitTests.Infrastructure;

/// <summary>The operations of the <c>AddAnalysisHold</c> migration, read without a database (additive: one column, one widened check).</summary>
public sealed class AddAnalysisHoldMigrationTests
{
    private readonly AddAnalysisHold _migration = new();

    [Fact]
    [Trait("AC", "FEAT-017/NFR-Migrations")]
    public void Migration_Id_EndsWithTheAgreedName()
    {
        var attribute = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(AddAnalysisHold), typeof(MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_AddAnalysisHold");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public void Up_AddsOneColumnAndWidensTheCheck()
    {
        var up = _migration.UpOperations;

        var column = up.OfType<AddColumnOperation>().ShouldHaveSingleItem();
        column.Name.ShouldBe("AnalysisHeld");
        column.Table.ShouldBe("Listings");
        column.Schema.ShouldBe("ai");
        column.IsNullable.ShouldBeFalse();
        column.DefaultValue.ShouldBe(false);
        up.OfType<DropCheckConstraintOperation>().ShouldHaveSingleItem().Name.ShouldBe("CK_Listings_AnalysisState");
        up.OfType<AddCheckConstraintOperation>().ShouldHaveSingleItem().Sql.ShouldBe("[AnalysisState] BETWEEN 0 AND 6");
        up.Count.ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public void Up_HasNoDataStatement()
    {
        _migration.UpOperations.OfType<SqlOperation>().ShouldBeEmpty();
        _migration.UpOperations.OfType<DropColumnOperation>().ShouldBeEmpty();
        _migration.UpOperations.OfType<DropTableOperation>().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public void Down_Reverts()
    {
        var down = _migration.DownOperations;

        down.OfType<DropColumnOperation>().ShouldHaveSingleItem().Name.ShouldBe("AnalysisHeld");
        down.OfType<AddCheckConstraintOperation>().ShouldHaveSingleItem().Sql.ShouldBe("[AnalysisState] BETWEEN 0 AND 5");
    }
}
