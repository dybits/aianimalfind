using AIAnimalFind.Migrator.Model;
using AIAnimalFind.Migrator.Reporting;

namespace AIAnimalFind.Migrator.UnitTests.Reporting;

public sealed class VsoTextTests
{
    [Fact]
    [Trait("AC", "FEAT-024/US-4/S6")]
    public void Sanitize_AgentCommandInASqlMessage_IsNeutralised()
    {
        var text = VsoText.Sanitize("Invalid column\n##vso[task.complete result=Succeeded]\r\nnext");

        text.ShouldNotContain("##vso[");
        text.ShouldNotContain("\n");
        text.ShouldNotContain("\r");
        text.ShouldContain("task.complete result=Succeeded");
    }

    [Theory]
    [InlineData("##vs##vso[o[task.complete]")]
    [InlineData("##VSO[task.complete]")]
    [InlineData("##[error]fake")]
    [Trait("AC", "FEAT-024/US-4/S6")]
    public void Sanitize_NestedOrDifferentlyCasedMarkers_AreRemovedCompletely(string input)
    {
        var text = VsoText.Sanitize(input);

        text.ShouldNotContain("##vso[", Case.Insensitive);
        text.ShouldNotContain("##[");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S6")]
    public void LogIssue_SanitizesTheMessage_AndRestrictsTheType()
    {
        VsoText.LogIssue("warning", "x ##vso[task.complete]").ShouldBe("##vso[task.logissue type=warning]x task.complete]");
        Should.Throw<ArgumentException>(() => VsoText.LogIssue("info", "x"));
    }

    [Theory]
    [InlineData("bad name", "True")]
    [InlineData("name;x", "True")]
    [InlineData("1abc", "True")]
    [InlineData("destructive", "True\n##vso[task.complete]")]
    [InlineData("destructive", "a##vso[b")]
    [Trait("AC", "FEAT-024/US-4/S6")]
    public void SetOutput_RefusesBadNamesAndValues(string name, string value)
    {
        Should.Throw<ArgumentException>(() => VsoText.SetOutput(name, value));
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S1")]
    public void SetOutput_ValidInput_WritesAnOutputVariable()
    {
        VsoText.SetOutput("destructive", "True").ShouldBe("##vso[task.setvariable variable=destructive;isOutput=true]True");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S1")]
    public void UploadSummary_RefusesALineBreak()
    {
        VsoText.UploadSummary("/a/b.md").ShouldBe("##vso[task.uploadsummary]/a/b.md");
        Should.Throw<ArgumentException>(() => VsoText.UploadSummary("/a\n/b.md"));
    }
}

public sealed class ReportWriterTests
{
    private static MigrationInfo Expand(string id) => new(id, Verdict.Expand);

    private static MigrationInfo Drop(string id) => new(id, Verdict.Destructive(["DropColumn main.Listings.Foo"]));

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S1")]
    public void PrReport_ExpandOnly_HasTheExactLine()
    {
        var lines = ReportWriter.PrReport([new NewMigrations("main", [Expand("20261201000000_AddFoo")])]);

        lines.ShouldBe(["main: 1 new - AddFoo - expand-only"]);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S2")]
    public void PrReport_Destructive_NamesTheReason()
    {
        var lines = ReportWriter.PrReport([new NewMigrations("main", [Drop("20261201000000_DropFoo")])]);

        lines.ShouldBe(["main: 1 new - DropFoo - destructive: DropColumn main.Listings.Foo"]);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S1")]
    public void PrReport_SeveralDatabases_AreInFixedOrder_AndSeveralMigrationsAreJoined()
    {
        var lines = ReportWriter.PrReport(
        [
            new NewMigrations("ai", [Expand("20261201000000_AddX")]),
            new NewMigrations("auth", [Expand("20261201000001_AddA"), Expand("20261201000002_AddB")]),
        ]);

        lines.ShouldBe(["auth: 2 new - AddA, AddB - expand-only", "ai: 1 new - AddX - expand-only"]);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S3")]
    public void PrReport_Nothing_SaysNoNewMigrations()
    {
        ReportWriter.PrReport([]).ShouldBe(["no new migrations"]);
        ReportWriter.PrReport([new NewMigrations("main", [])]).ShouldBe(["no new migrations"]);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S1")]
    public void RunSummary_ShowsEveryDatabase_AndTheFailureWithoutAgentCommands()
    {
        var record = new MigrationRecord(
            "failed",
            [
                new DatabaseResult("auth", 8, 1, ["20261201000000_AddA"], DatabaseStatus.Applied, 1.5, null, null, null),
                new DatabaseResult("main", 11, 1, [], DatabaseStatus.Failed, 2.5, "20261201000001_AddB", 2714, "There is already an object ##vso[task.complete]"),
                new DatabaseResult("ai", 5, 0, [], DatabaseStatus.NotAttempted, 0, null, null, null),
            ]);

        var text = ReportWriter.RunSummary(record);

        text.ShouldContain("| auth | 8 | 1 | 1 | applied | 1.5 s |");
        text.ShouldContain("| main | 11 | 1 | 0 | failed | 2.5 s |");
        text.ShouldContain("| ai | 5 | 0 | 0 | not-attempted | 0.0 s |");
        text.ShouldContain("Failed: main / 20261201000001_AddB (SQL error 2714)");
        text.ShouldNotContain("##vso[");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void PlanSummary_MentionsTheGateOnlyWhenDestructive()
    {
        var expand = SchemaPlan.Create([new DatabasePlan("main", 2, [Expand("20261201000000_AddFoo")], [])]);
        var destructive = SchemaPlan.Create([new DatabasePlan("main", 2, [Drop("20261201000000_DropFoo")], [])]);

        ReportWriter.PlanSummary(expand).ShouldContain("No approval is needed.");
        ReportWriter.PlanSummary(destructive).ShouldContain("stops at the schema approval gate");
        ReportWriter.PlanSummary(destructive).ShouldContain("20261201000000_DropFoo - destructive: DropColumn main.Listings.Foo");
    }
}
