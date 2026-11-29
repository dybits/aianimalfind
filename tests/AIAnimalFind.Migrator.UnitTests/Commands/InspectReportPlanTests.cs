using System.Text.Json;
using AIAnimalFind.Migrator.Cli;
using AIAnimalFind.Migrator.Commands;
using AIAnimalFind.Migrator.Ef;
using AIAnimalFind.Migrator.Model;

namespace AIAnimalFind.Migrator.UnitTests.Commands;

public sealed class InspectCommandTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly StringWriter _output = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S4")]
    public void Inspect_ModelChangeWithoutAMigration_FailsAndNamesTheDatabase()
    {
        var catalog = new FakeCatalog();
        catalog.Migrations["main"].Add(Fixtures.Expand("20261201000000_AddFoo"));
        catalog.Drift.Add("main");

        var exit = new InspectCommand(catalog, new ToolLog(_output)).Run(_dir.Path);

        exit.ShouldBe(1);
        _output.ToString().ShouldContain("##vso[task.logissue type=error]model change without a migration in main");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S4")]
    public void Inspect_Clean_WritesMigrationsJsonAndOneReviewScriptPerDatabase()
    {
        var catalog = new FakeCatalog();
        catalog.Migrations["main"].AddRange([Fixtures.Expand("20261201000000_AddFoo"), Fixtures.Drop("20261201000001_DropBar")]);

        var exit = new InspectCommand(catalog, new ToolLog(_output)).Run(_dir.Path);

        exit.ShouldBe(0);
        var file = JsonSerializer.Deserialize<InspectFile>(_dir.Read("migrations.json"), JsonFiles.Options)!;
        file.Databases.Select(d => d.Database).ShouldBe(["auth", "main", "ai"]);
        file.Databases[1].Migrations.Select(m => m.Verdict).ShouldBe(["expand", "destructive"]);
        file.Databases[1].Migrations[1].Reasons.ShouldBe(["DropColumn main.Listings.Foo"]);
        foreach (var db in DatabaseNames.All)
        {
            _dir.Read($"review-{db}.sql").ShouldContain($"script {db}");
            _dir.Read($"review-{db}.sql").ShouldContain("idempotent=True");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S4")]
    public void Inspect_RealMigrations_AreCleanAndWriteAllFiles()
    {
        // The local check of T13: no network, no database, no token.
        var exit = new InspectCommand(new EfMigrationCatalog(), new ToolLog(_output)).Run(_dir.Path);

        exit.ShouldBe(0, _output.ToString());
        File.Exists(_dir.File("migrations.json")).ShouldBeTrue();
        _dir.Read("review-main.sql").ShouldContain("20261123181355_ChipMatching");
    }
}

public sealed class ReportCommandTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly StringWriter _output = new();
    private readonly FakeCatalog _catalog = new();

    public ReportCommandTests()
    {
        _catalog.Migrations["main"].AddRange([Fixtures.Expand("20261101000000_Old"), Fixtures.Expand("20261201000000_AddFoo"), Fixtures.Drop("20261201000001_DropBar")]);
        _catalog.Migrations["auth"].Add(Fixtures.Expand("20261201000002_AddAuthThing"));
    }

    public void Dispose() => _dir.Dispose();

    private string Files(params string[] lines)
    {
        var path = _dir.File("added.txt");
        File.WriteAllLines(path, lines);
        return path;
    }

    private int Run(string? baseFiles) => new ReportCommand(_catalog, new ToolLog(_output)).Run(baseFiles, _dir.Path);

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S1")]
    public void Report_NewExpandMigration_PrintsTheExpandOnlyLine()
    {
        var exit = Run(Files("src/Services/Main/Main.Infrastructure/Persistence/Migrations/20261201000000_AddFoo.cs"));

        exit.ShouldBe(0);
        _output.ToString().ShouldContain("main: 1 new - AddFoo - expand-only");
        _output.ToString().ShouldNotContain("task.logissue");
        _output.ToString().ShouldContain("##vso[task.uploadsummary]");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S2")]
    public void Report_NewDestructiveMigration_PrintsTheReason_AndWarnsAboutTheGate()
    {
        var exit = Run(Files("src/Services/Main/Main.Infrastructure/Persistence/Migrations/20261201000001_DropBar.cs"));

        exit.ShouldBe(0);
        var text = _output.ToString();
        text.ShouldContain("main: 1 new - DropBar - destructive: DropColumn main.Listings.Foo");
        text.ShouldContain("##vso[task.logissue type=warning]main: 20261201000001_DropBar is destructive");
        text.ShouldContain("will stop at the schema approval gate after merge");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S3")]
    public void Report_NoMigrationFiles_SaysNoNewMigrations_AndIgnoresDesignerSnapshotAndOtherFiles()
    {
        var exit = Run(Files(
            "src/Services/Main/Main.Infrastructure/Persistence/Migrations/20261201000000_AddFoo.Designer.cs",
            "src/Services/Main/Main.Infrastructure/Persistence/Migrations/MainDbContextModelSnapshot.cs",
            "src/Services/Main/Main.Api/Program.cs",
            "tests/Main.UnitTests/Migrations/20261201000000_AddFoo.cs",
            "docs/readme.md"));

        exit.ShouldBe(0);
        _output.ToString().ShouldContain("no new migrations");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S3")]
    public void Report_BaseListMissing_IsAWarning_NotAFailure()
    {
        Run(_dir.File("does-not-exist.txt")).ShouldBe(0);
        Run(null).ShouldBe(0);

        _output.ToString().ShouldContain("##vso[task.logissue type=warning]base unknown");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S1")]
    public void Report_SeveralServices_MapToTheirDatabases_AndAcceptWindowsSeparators()
    {
        Run(Files(
            @"src\Services\Auth\Auth.Infrastructure\Persistence\Migrations\20261201000002_AddAuthThing.cs",
            "src/Services/Main/Main.Infrastructure/Persistence/Migrations/20261201000000_AddFoo.cs"));

        var text = _output.ToString();
        text.ShouldContain("auth: 1 new - AddAuthThing - expand-only");
        text.ShouldContain("main: 1 new - AddFoo - expand-only");
        text.IndexOf("auth:", StringComparison.Ordinal).ShouldBeLessThan(text.IndexOf("main:", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S1")]
    public void AddedMigrationIds_OnlyAcceptsTheServiceInfrastructureMigrationsFolders()
    {
        var added = ReportCommand.AddedMigrationIds(
        [
            "src/Services/AiAnalysis/AiAnalysis.Infrastructure/Persistence/Migrations/20261201000000_AddX.cs",
            "src/Services/Main/Main.Application/Migrations/20261201000000_AddY.cs",
            "src/Services/Main/Main.Infrastructure/Persistence/Migrations/2026120100000_TooShort.cs",
        ]);

        added.ShouldBe([("ai", "20261201000000_AddX")]);
    }
}

public sealed class PlanCommandTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly StringWriter _output = new();
    private readonly FakeCatalog _catalog = new();
    private readonly FakeConnector _connector = new();

    public PlanCommandTests()
    {
        _catalog.Migrations["auth"].Add(Fixtures.Expand("20261001000000_AuthOld"));
        _catalog.Migrations["main"].AddRange([Fixtures.Expand("20261001000000_MainOld"), Fixtures.Expand("20261201000000_AddFoo"), Fixtures.Drop("20261201000001_DropBar")]);
        _connector.Sessions["auth"] = new FakeSession(["20261001000000_AuthOld"], []);
        _connector.Sessions["main"] = new FakeSession(["20261001000000_MainOld"], []);
    }

    public void Dispose() => _dir.Dispose();

    private Task<int> RunAsync(params string[] databases) =>
        new PlanCommand(_catalog, _connector, new ToolLog(_output)).RunAsync(databases, _dir.Path, CancellationToken.None);

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S1")]
    public async Task Plan_WritesThePlanAndTheExactSql_AndSetsTheOutputs()
    {
        var exit = await RunAsync("auth", "main");

        exit.ShouldBe(0);
        var plan = JsonSerializer.Deserialize<SchemaPlan>(_dir.Read("schema-plan.json"), JsonFiles.Options)!;
        plan.Destructive.ShouldBeTrue();
        plan.PendingCount.ShouldBe(2);
        plan.Databases.Select(d => d.Database).ShouldBe(["auth", "main"]);
        plan.Databases[1].Pending.Select(p => p.Id).ShouldBe(["20261201000000_AddFoo", "20261201000001_DropBar"]);
        _dir.Read("pending-main.sql").ShouldContain("from=20261001000000_MainOld to=latest idempotent=False");
        _dir.Read("pending-auth.sql").ShouldContain("nothing pending in auth");
        var log = _output.ToString();
        log.ShouldContain("##vso[task.setvariable variable=destructive;isOutput=true]True");
        log.ShouldContain("##vso[task.setvariable variable=pendingCount;isOutput=true]2");
        log.ShouldContain("##vso[task.uploadsummary]");
        log.ShouldContain("##vso[task.logissue type=warning]main: 20261201000001_DropBar is destructive");
        _connector.Sessions.Values.ShouldAllBe(s => s.MigrateCalls == 0);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S1")]
    public async Task Plan_ExpandOnly_SetsDestructiveFalse()
    {
        _catalog.Migrations["main"].RemoveAt(2);

        var exit = await RunAsync("main");

        exit.ShouldBe(0);
        _output.ToString().ShouldContain("variable=destructive;isOutput=true]False");
        _output.ToString().ShouldContain("variable=pendingCount;isOutput=true]1");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S4")]
    public async Task Plan_SchemaAheadWithPending_FailsWithExitTwo()
    {
        _connector.Sessions["main"] = new FakeSession(["20261001000000_MainOld", "20269999000000_Future"], []);

        var exit = await RunAsync("main");

        exit.ShouldBe(2);
        _output.ToString().ShouldContain("ahead of this build");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S4")]
    public async Task Plan_SchemaAheadWithNothingPending_IsOnlyAWarning()
    {
        _catalog.Migrations["main"].RemoveRange(1, 2);
        _connector.Sessions["main"] = new FakeSession(["20261001000000_MainOld", "20269999000000_Future"], []);

        var exit = await RunAsync("main");

        exit.ShouldBe(0);
        _output.ToString().ShouldContain("task.logissue type=warning]database main has migrations this build does not know");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S4")]
    public async Task Plan_OnlyOpensTheRequestedDatabases()
    {
        await RunAsync("auth");

        _connector.Opened.ShouldBe(["auth"]);
    }
}
