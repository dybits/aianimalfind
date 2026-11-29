using AIAnimalFind.Migrator.Classification;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace AIAnimalFind.Migrator.UnitTests.Classification;

/// <summary>Review finding 1: a drop that the same migration re-creates by name (EF's output for a changed index or check) is expand; everything else stays gated.</summary>
public sealed class DropRecreatePairTests
{
    private static DropIndexOperation DropIndex(string name = "IX_A", string table = "T") => new() { Schema = "main", Table = table, Name = name };

    private static CreateIndexOperation CreateIndex(string name = "IX_A", string table = "T") => new() { Schema = "main", Table = table, Name = name, Columns = ["C"] };

    private static DropForeignKeyOperation DropFk(string name = "FK_A") => new() { Schema = "main", Table = "T", Name = name };

    private static AddForeignKeyOperation AddFk(string name = "FK_A") => new() { Schema = "main", Table = "T", Name = name, Columns = ["C"], PrincipalTable = "P" };

    private static DropCheckConstraintOperation DropCheck(string name = "CK_A") => new() { Schema = "main", Table = "T", Name = name };

    private static AddCheckConstraintOperation AddCheck(string name = "CK_A") => new() { Schema = "main", Table = "T", Name = name, Sql = "[C] > 0" };

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S1")]
    public void Classify_PairedIndexForeignKeyAndCheck_AreExpand()
    {
        MigrationClassifier.Classify([DropIndex(), CreateIndex()]).IsDestructive.ShouldBeFalse();
        MigrationClassifier.Classify([DropFk(), AddFk()]).IsDestructive.ShouldBeFalse();
        MigrationClassifier.Classify([DropCheck(), AddCheck()]).IsDestructive.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S1")]
    public void Classify_PairingIsCaseInsensitive_AndSeparatedByOtherExpandOperations()
    {
        var verdict = MigrationClassifier.Classify([DropIndex("ix_a"), new CreateTableOperation { Schema = "main", Name = "X" }, CreateIndex("IX_A")]);

        verdict.IsDestructive.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void Classify_UnpairedDrops_StayDestructiveWithTheirReason()
    {
        MigrationClassifier.Classify([DropIndex()]).Reasons.ShouldBe(["DropIndex main.T.IX_A"]);
        MigrationClassifier.Classify([DropFk()]).Reasons.ShouldBe(["DropForeignKey main.T.FK_A"]);
        MigrationClassifier.Classify([DropCheck()]).Reasons.ShouldBe(["DropCheckConstraint main.T.CK_A"]);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void Classify_CreateBeforeDrop_IsDestructive()
    {
        MigrationClassifier.Classify([CreateIndex(), DropIndex()]).IsDestructive.ShouldBeTrue();
    }

    [Theory]
    [InlineData("IX_OTHER", "T")]
    [InlineData("IX_A", "OTHER")]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void Classify_CreateWithAnotherNameOrTable_IsDestructive(string name, string table)
    {
        MigrationClassifier.Classify([DropIndex(), CreateIndex(name, table)]).IsDestructive.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void Classify_KindMustMatch_AnIndexDropIsNotPairedWithACheck()
    {
        MigrationClassifier.Classify([DropIndex("X"), AddCheck("X")]).IsDestructive.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void Classify_PairedDropPlusADropColumn_IsDestructiveForTheColumnOnly()
    {
        var verdict = MigrationClassifier.Classify([DropIndex(), CreateIndex(), new DropColumnOperation { Schema = "main", Table = "T", Name = "Old" }]);

        verdict.Reasons.ShouldBe(["DropColumn main.T.Old"]);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void Classify_TwoDropsOneCreate_LeavesOneDropGated()
    {
        var verdict = MigrationClassifier.Classify([DropIndex(), DropIndex(), CreateIndex()]);

        verdict.Reasons.ShouldBe(["DropIndex main.T.IX_A"]);
    }
}
