using Main.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Main.UnitTests.Persistence;

/// <summary>
/// The operations of the <c>AddReportingViewsAuditTriggerAndMasking</c> migration, read without a database: four reporting views, the
/// append-only trigger of the moderation audit trail and the masks on personal data.
/// </summary>
public sealed class AddReportingViewsAuditTriggerAndMaskingMigrationTests
{
    private readonly AddReportingViewsAuditTriggerAndMasking _migration = new();

    private List<string> Up => [.. _migration.UpOperations.Select(operation => operation.ShouldBeOfType<SqlOperation>().Sql)];

    private List<string> Down => [.. _migration.DownOperations.Select(operation => operation.ShouldBeOfType<SqlOperation>().Sql)];

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    [InlineData("vw_PublicListings")]
    [InlineData("vw_OpenReports")]
    [InlineData("vw_ReportHandlingByMonth")]
    [InlineData("vw_ContactRequestOutcomes")]
    public void Up_CreatesEachView_AndDownDropsIt(string view)
    {
        Up.Count(sql => sql.StartsWith($"CREATE VIEW [main].[{view}] AS", StringComparison.Ordinal)).ShouldBe(1);
        Down.ShouldContain($"DROP VIEW [main].[{view}];");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void PublicListingsView_ShowsActiveListingsWithoutPrivateColumns()
    {
        var view = Up.Single(sql => sql.Contains("[vw_PublicListings]", StringComparison.Ordinal));

        view.ShouldContain("WHERE l.[Status] = 1 AND l.[IsDeleted] = 0");
        view.ShouldContain("[PublicLocation]");
        view.ShouldNotContain("l.[Location]");
        view.ShouldNotContain("ChipNumber");
        view.ShouldNotContain("AuthorId");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Trigger_FiresOnUpdateAndDeleteOnly_AndAllowsOnlyClearingTheActorEmail()
    {
        var trigger = Up.Single(sql => sql.StartsWith("CREATE TRIGGER", StringComparison.Ordinal));

        trigger.ShouldContain("[main].[TR_ModerationActions_AppendOnly] ON [main].[ModerationActions]");
        trigger.ShouldContain("AFTER UPDATE, DELETE");
        trigger.ShouldNotContain("INSERT,");
        trigger.ShouldContain("rows cannot be deleted");
        trigger.ShouldContain("i.[ActorEmail] IS NOT NULL AND (d.[ActorEmail] IS NULL OR i.[ActorEmail] <> d.[ActorEmail])");

        foreach (var column in new[] { "ListingId", "ActorUserId", "Action", "Reason", "OccurredAt", "ActiveLimitApplied", "ResultingStatus" })
        {
            trigger.ShouldContain($"i.[{column}]");
        }

        Down.ShouldContain("DROP TRIGGER [main].[TR_ModerationActions_AppendOnly];");
    }

    [Theory]
    [Trait("AC", "FEAT-011/NFR-privacy")]
    [InlineData("Authors", "Email", "email()")]
    [InlineData("ModerationActions", "ActorEmail", "email()")]
    [InlineData("Listings", "ChipNumber", "partial(0, \"***********\", 4)")]
    public void Up_MasksEachPersonalColumn_AndDownRemovesTheMask(string table, string column, string function)
    {
        Up.ShouldContain($"ALTER TABLE [main].[{table}] ALTER COLUMN [{column}] ADD MASKED WITH (FUNCTION = '{function}');");
        Down.ShouldContain($"ALTER TABLE [main].[{table}] ALTER COLUMN [{column}] DROP MASKED;");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public void Up_AndDown_HaveOneStatementPerOperation_WithoutEmptyLines()
    {
        // CREATE VIEW and CREATE TRIGGER must be alone in a batch, and db/generate-ddl.ps1 starts a new batch at every empty line.
        Up.Count.ShouldBe(8);
        Down.Count.ShouldBe(8);

        foreach (var sql in Up.Concat(Down))
        {
            sql.ReplaceLineEndings("\n").ShouldNotContain("\n\n");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public void Migration_Id_ComesAfterTheContactRequestsMigration()
    {
        var attribute = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(AddReportingViewsAuditTriggerAndMasking), typeof(MigrationAttribute))!;
        var previous = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(AddContactRequests), typeof(MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_AddReportingViewsAuditTriggerAndMasking");
        string.CompareOrdinal(attribute.Id, previous.Id).ShouldBeGreaterThan(0);
    }
}
