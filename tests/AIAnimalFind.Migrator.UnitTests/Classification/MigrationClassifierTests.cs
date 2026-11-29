using AIAnimalFind.Migrator.Classification;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace AIAnimalFind.Migrator.UnitTests.Classification;

public sealed class MigrationClassifierTests
{
    private sealed class UnknownOperation : MigrationOperation;

    public static TheoryData<string, MigrationOperation> ExpandOperations() => new()
    {
        { "CreateTable", new CreateTableOperation { Schema = "main", Name = "T" } },
        { "AddColumn", new AddColumnOperation { Schema = "main", Table = "T", Name = "C", ClrType = typeof(int) } },
        { "CreateIndex", new CreateIndexOperation { Schema = "main", Table = "T", Name = "IX", Columns = ["C"] } },
        { "AddForeignKey", new AddForeignKeyOperation { Schema = "main", Table = "T", Name = "FK", Columns = ["C"], PrincipalTable = "P" } },
        { "AddPrimaryKey", new AddPrimaryKeyOperation { Schema = "main", Table = "T", Name = "PK", Columns = ["C"] } },
        { "AddUniqueConstraint", new AddUniqueConstraintOperation { Schema = "main", Table = "T", Name = "UQ", Columns = ["C"] } },
        { "AddCheckConstraint", new AddCheckConstraintOperation { Schema = "main", Table = "T", Name = "CK", Sql = "[C] > 0" } },
        { "EnsureSchema", new EnsureSchemaOperation { Name = "main" } },
        { "CreateSequence", new CreateSequenceOperation { Schema = "main", Name = "S", ClrType = typeof(long) } },
        { "RenameIndex", new RenameIndexOperation { Schema = "main", Table = "T", Name = "IX", NewName = "IY" } },
        { "InsertData", new InsertDataOperation { Schema = "main", Table = "T", Columns = ["C"], Values = new object[,] { { 1 } } } },
    };

    public static TheoryData<string, MigrationOperation, string> DestructiveOperations() => new()
    {
        { "DropColumn", new DropColumnOperation { Schema = "main", Table = "Listings", Name = "Foo" }, "DropColumn main.Listings.Foo" },
        { "DropTable", new DropTableOperation { Schema = "main", Name = "T" }, "DropTable main.T" },
        { "DropIndex", new DropIndexOperation { Schema = "main", Table = "T", Name = "IX" }, "DropIndex main.T.IX" },
        { "DropForeignKey", new DropForeignKeyOperation { Schema = "main", Table = "T", Name = "FK" }, "DropForeignKey main.T.FK" },
        { "DropPrimaryKey", new DropPrimaryKeyOperation { Schema = "main", Table = "T", Name = "PK" }, "DropPrimaryKey main.T.PK" },
        { "DropUniqueConstraint", new DropUniqueConstraintOperation { Schema = "main", Table = "T", Name = "UQ" }, "DropUniqueConstraint main.T.UQ" },
        { "DropCheckConstraint", new DropCheckConstraintOperation { Schema = "main", Table = "T", Name = "CK" }, "DropCheckConstraint main.T.CK" },
        { "DropSchema", new DropSchemaOperation { Name = "main" }, "DropSchema main" },
        { "DropSequence", new DropSequenceOperation { Schema = "main", Name = "S" }, "DropSequence main.S" },
        { "RenameTable", new RenameTableOperation { Schema = "main", Name = "T", NewName = "U" }, "RenameTable main.T" },
        { "RenameColumn", new RenameColumnOperation { Schema = "main", Table = "T", Name = "C", NewName = "D" }, "RenameColumn main.T.C" },
        { "RenameSequence", new RenameSequenceOperation { Schema = "main", Name = "S", NewName = "U" }, "RenameSequence main.S" },
        { "UpdateData", new UpdateDataOperation { Schema = "main", Table = "T", KeyColumns = ["Id"], KeyValues = new object[,] { { 1 } }, Columns = ["C"], Values = new object[,] { { 1 } } }, "UpdateData main.T" },
        { "DeleteData", new DeleteDataOperation { Schema = "main", Table = "T", KeyColumns = ["Id"], KeyValues = new object[,] { { 1 } } }, "DeleteData main.T" },
        { "AlterTable (unknown to the allow-list)", new AlterTableOperation { Schema = "main", Name = "T" }, "AlterTable main.T" },
        { "unknown operation type", new UnknownOperation(), "Unknown" },
    };

    private static AlterColumnOperation Alter(
        Type clr, bool nullable, int? maxLength, Type oldClr, bool oldNullable, int? oldMaxLength) => new()
        {
            Schema = "main",
            Table = "T",
            Name = "C",
            ClrType = clr,
            IsNullable = nullable,
            MaxLength = maxLength,
            OldColumn = new AddColumnOperation { ClrType = oldClr, IsNullable = oldNullable, MaxLength = oldMaxLength },
        };

    [Theory]
    [MemberData(nameof(ExpandOperations))]
    [Trait("AC", "FEAT-024/US-4/S1")]
    public void Classify_ExpandOperation_IsExpand(string name, MigrationOperation operation)
    {
        MigrationClassifier.Classify([operation]).IsDestructive.ShouldBeFalse(name);
    }

    [Theory]
    [MemberData(nameof(DestructiveOperations))]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void Classify_DestructiveOrUnknownOperation_IsDestructiveWithReason(string name, MigrationOperation operation, string reason)
    {
        var verdict = MigrationClassifier.Classify([operation]);

        verdict.IsDestructive.ShouldBeTrue(name);
        verdict.Reasons.ShouldBe([reason]);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S1")]
    public void Classify_NoOperations_IsExpand()
    {
        MigrationClassifier.Classify([]).IsDestructive.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void Classify_ExpandPlusOneDestructive_ListsOnlyTheDestructiveReason()
    {
        var verdict = MigrationClassifier.Classify(
        [
            new CreateTableOperation { Schema = "main", Name = "T" },
            new DropColumnOperation { Schema = "main", Table = "Listings", Name = "Foo" },
        ]);

        verdict.IsDestructive.ShouldBeTrue();
        verdict.Reasons.ShouldBe(["DropColumn main.Listings.Foo"]);
    }

    [Theory]
    [InlineData(false, true, null, null, true)] // NOT NULL -> NULL
    [InlineData(true, true, 100, 200, true)] // longer
    [InlineData(true, true, 100, null, true)] // unbounded
    [InlineData(true, true, 200, 100, false)] // narrower
    [InlineData(true, true, null, 100, false)] // unbounded -> bounded
    [InlineData(true, false, 100, 100, false)] // NULL -> NOT NULL
    [InlineData(true, true, 100, 100, false)] // nothing provably wider
    [InlineData(false, true, 200, 100, false)] // nullable widened but length narrowed
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void Classify_AlterColumn_IsExpandOnlyWhenItWidens(bool oldNullable, bool nullable, int? oldLength, int? newLength, bool expand)
    {
        var operation = Alter(typeof(string), nullable, newLength, typeof(string), oldNullable, oldLength);

        MigrationClassifier.Classify([operation]).IsDestructive.ShouldBe(!expand);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void Classify_AlterColumnWithATypeChange_IsDestructive()
    {
        var operation = Alter(typeof(long), nullable: true, maxLength: null, typeof(int), oldNullable: false, oldMaxLength: null);

        var verdict = MigrationClassifier.Classify([operation]);

        verdict.Reasons.ShouldBe(["AlterColumn type change main.T.C"]);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S1")]
    public void Classify_DownOperationsAreNeverLookedAt_OnlyUpIsPassedIn()
    {
        // The classifier takes the Up list only; a migration that drops a table in Down (InitialAuthSchema) is expand.
        var up = new MigrationOperation[] { new CreateTableOperation { Schema = "auth", Name = "Users" } };

        MigrationClassifier.Classify(up).IsDestructive.ShouldBeFalse();
    }

    [Theory]
    [InlineData("CREATE VIEW reporting.V AS SELECT 1 AS One", true)]
    [InlineData("create view reporting.v as select 1 as one", true)]
    [InlineData("CREATE OR ALTER VIEW reporting.V AS SELECT 1 AS One", true)]
    [InlineData("/* DROP */ CREATE VIEW reporting.V AS SELECT 1 AS One", true)]
    [InlineData("-- DROP TABLE x\nCREATE VIEW reporting.V AS SELECT 1 AS One", true)]
    [InlineData("CREATE VIEW reporting.V AS SELECT 1 AS One\nGO\nCREATE VIEW reporting.W AS SELECT 2 AS Two", true)]
    [InlineData("CREATE TRIGGER t ON main.T AFTER INSERT AS SELECT 1", false)]
    [InlineData("CREATE OR ALTER TRIGGER t ON main.T AFTER INSERT AS SELECT 1", false)]
    [InlineData("create trigger t on database for ddl_database_level_events as select 1", false)]
    [InlineData("CREATE TRIGGER t ON main.T AFTER INSERT AS INSERT main.Copy SELECT * FROM inserted", false)]
    [InlineData("CREATE SPATIAL INDEX SIX_T ON main.T (Location) USING GEOGRAPHY_AUTO_GRID", true)]
    [InlineData("CREATE SPATIAL INDEX SIX_T ON main.T (Location); DROP TABLE main.T", false)]
    [InlineData("", true)]
    [InlineData("EXEC('CREATE VIEW v AS SELECT 1')", false)]
    [InlineData("EXECUTE sp_executesql N'x'", false)]
    [InlineData("UPDATE main.T SET C = 1", false)]
    [InlineData("update main.T set c = 1", false)]
    [InlineData("DELETE FROM main.T", false)]
    [InlineData("DROP VIEW reporting.V", false)]
    [InlineData("TRUNCATE TABLE main.T", false)]
    [InlineData("ALTER TABLE main.T ALTER COLUMN Email ADD MASKED WITH (FUNCTION = 'email()')", false)]
    [InlineData("ALTER   TABLE main.T ADD X int", false)]
    [InlineData("CREATE VIEW v AS SELECT 1 INTO t", false)]
    [InlineData("CREATE VIEW v AS SELECT 1; DROP TABLE main.T", false)]
    [InlineData("SELECT '--' ; DROP TABLE main.T", false)]
    [InlineData("CREATE VIEW v AS SELECT '--'; DROP TABLE main.T", false)]
    [InlineData("MERGE main.T USING x ON 1=1 WHEN MATCHED THEN DELETE;", false)]
    [InlineData("GRANT SELECT ON main.T TO public", false)]
    [InlineData("REVOKE SELECT ON main.T FROM public", false)]
    [InlineData("DENY SELECT ON main.T TO public", false)]
    [InlineData("CREATE VIEW v AS SELECT * FROM sp_who", false)]
    [InlineData("INSERT INTO main.T VALUES (1)", false)]
    [InlineData("CREATE VIEW v AS SELECT 1; ALTER ROLE db_owner ADD MEMBER [x]", false)]
    [InlineData("CREATE VIEW v AS SELECT 1; ALTER AUTHORIZATION ON SCHEMA::main TO dbo", false)]
    [InlineData("CREATE VIEW v AS SELECT 1; ALTER INDEX IX ON main.T DISABLE", false)]
    [InlineData("CREATE VIEW v AS SELECT 1; ALTER USER u WITH LOGIN = x", false)]
    [InlineData("CREATE VIEW v AS SELECT 1; DBCC SHRINKDATABASE (main)", false)]
    [InlineData("CREATE VIEW v AS SELECT * FROM OPENROWSET(BULK 'x', SINGLE_BLOB) AS d", false)]
    [InlineData("CREATE VIEW v AS SELECT 1; CREATE USER u WITHOUT LOGIN", false)]
    [InlineData("CREATE VIEW v AS SELECT 1; create login l with password = 'x'", false)]
    [InlineData("CREATE VIEW v AS SELECT 1; CREATE ROLE r", false)]
    [InlineData("CREATE VIEW v AS SELECT 1; SET IDENTITY_INSERT main.T ON", false)]
    [InlineData("CREATE OR ALTER VIEW v AS SELECT 1\nGO\nCREATE OR ALTER VIEW w AS SELECT 2", true)]
    [InlineData("CREATE OR ALTER VIEW v AS SELECT 1; ALTER VIEW w AS SELECT 2", false)]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void Classify_RawSql_IsExpandOnlyWhenAllowListedAndFreeOfForbiddenWords(string sql, bool expand)
    {
        var verdict = MigrationClassifier.Classify([new SqlOperation { Sql = sql }]);

        verdict.IsDestructive.ShouldBe(!expand, sql);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void Classify_UpdatedColumnNames_AreNotMistakenForTheUpdateKeyword()
    {
        var verdict = MigrationClassifier.Classify([new SqlOperation { Sql = "CREATE VIEW reporting.V AS SELECT UpdatedAt, DeletedAt FROM main.T" }]);

        verdict.IsDestructive.ShouldBeFalse();
    }
}
