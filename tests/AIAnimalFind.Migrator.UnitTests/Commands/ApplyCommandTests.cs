using System.Text.Json;
using AIAnimalFind.Migrator.Cli;
using AIAnimalFind.Migrator.Commands;
using AIAnimalFind.Migrator.Connection;
using AIAnimalFind.Migrator.Model;
using AIAnimalFind.Migrator.Planning;
using Microsoft.Extensions.Time.Testing;

namespace AIAnimalFind.Migrator.UnitTests.Commands;

public sealed class ApplyCommandTests : IDisposable
{
    private const string AuthOld = "20261001000000_AuthOld";
    private const string AuthNew = "20261201000000_AddAuthThing";
    private const string MainOld = "20261001000000_MainOld";
    private const string MainNew = "20261201000001_AddMainThing";
    private const string MainDrop = "20261201000002_DropMainFoo";
    private const string AiOld = "20261001000000_AiOld";

    private readonly TempDirectory _dir = new();
    private readonly FakeCatalog _catalog = new();
    private readonly FakeConnector _connector = new();
    private readonly StringWriter _output = new();
    private readonly FakeTimeProvider _time = new();

    public ApplyCommandTests()
    {
        _catalog.Migrations["auth"].AddRange([Fixtures.Expand(AuthOld)]);
        _catalog.Migrations["main"].AddRange([Fixtures.Expand(MainOld)]);
        _catalog.Migrations["ai"].AddRange([Fixtures.Expand(AiOld)]);
        Open("auth", [AuthOld]);
        Open("main", [MainOld]);
        Open("ai", [AiOld]);
    }

    public void Dispose() => _dir.Dispose();

    private void Open(string database, string[] applied, params string[] onMigrate) =>
        _connector.Sessions[database] = new FakeSession(applied, onMigrate);

    private void AddPending(string database, params MigrationDefinition[] migrations)
    {
        _catalog.Migrations[database].AddRange(migrations);
        var session = _connector.Sessions[database];
        _connector.Sessions[database] = new FakeSession(session.Applied, migrations.Select(m => m.Id));
    }

    private ApplyCommand Command(FakeEvidence? evidence = null) =>
        new(_catalog, _connector, evidence ?? new FakeEvidence(true), _time, new ToolLog(_output));

    /// <summary>Writes the plan an approver would have seen: the pending state of the catalog against the current sessions.</summary>
    private string WritePlan()
    {
        var plans = DatabaseNames.All.Select(db =>
        {
            var applied = _connector.Sessions[db].Applied.ToHashSet(StringComparer.Ordinal);
            var pending = _catalog.Migrations[db]
                .Where(m => !applied.Contains(m.Id))
                .Select(m => new MigrationInfo(m.Id, AIAnimalFind.Migrator.Classification.MigrationClassifier.Classify(m.UpOperations)))
                .ToList();
            return new DatabasePlan(db, applied.Count, pending, []);
        }).ToList();
        var path = _dir.File("schema-plan.json");
        File.WriteAllText(path, JsonSerializer.Serialize(SchemaPlan.Create(plans), JsonFiles.Options));
        return path;
    }

    private Task<int> RunAsync(string plan, string approved = "False", string[]? databases = null) =>
        Command().RunAsync(plan, approved, databases ?? DatabaseNames.All.ToArray(), _dir.Path, CancellationToken.None);

    private Task<int> RunAsync(FakeEvidence evidence, string plan, string approved) =>
        Command(evidence).RunAsync(plan, approved, DatabaseNames.All.ToArray(), _dir.Path, CancellationToken.None);

    private MigrationRecord Record() =>
        JsonSerializer.Deserialize<MigrationRecord>(_dir.Read("migration-record.json"), JsonFiles.Options)!;

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S1")]
    public async Task Apply_OnlyMainPending_AppliesOnlyMain_AndVerifiesTheHistory()
    {
        AddPending("main", Fixtures.Expand(MainNew));

        var exit = await RunAsync(WritePlan());

        exit.ShouldBe(0);
        _connector.Sessions["main"].MigrateCalls.ShouldBe(1);
        _connector.Sessions["main"].Applied.ShouldContain(MainNew);
        _connector.Sessions["auth"].MigrateCalls.ShouldBe(0);
        _connector.Sessions["ai"].MigrateCalls.ShouldBe(0);
        var record = Record();
        record.Result.ShouldBe("applied");
        record.Databases.Select(d => d.Status).ShouldBe([DatabaseStatus.UpToDate, DatabaseStatus.Applied, DatabaseStatus.UpToDate]);
        record.Databases[1].Applied.ShouldBe([MainNew]);
        record.Databases[1].Before.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S2")]
    public async Task Apply_NothingPending_SaysZeroPending_AndNeverCallsMigrate()
    {
        var exit = await RunAsync(WritePlan());

        exit.ShouldBe(0);
        _connector.Sessions.Values.ShouldAllBe(s => s.MigrateCalls == 0);
        _output.ToString().ShouldContain("main: up to date, 0 pending");
        Record().Result.ShouldBe("up-to-date");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S3")]
    public async Task Apply_RunTwice_AppliesNothingTheSecondTime()
    {
        AddPending("main", Fixtures.Expand(MainNew));
        var plan = WritePlan();

        await RunAsync(plan);
        var second = await RunAsync(plan);

        second.ShouldBe(0);
        _connector.Sessions["main"].MigrateCalls.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S1")]
    public async Task Apply_OnlyTheRequestedDatabases_AreOpened()
    {
        AddPending("main", Fixtures.Expand(MainNew));

        var exit = await RunAsync(WritePlan(), databases: ["auth", "main"]);

        exit.ShouldBe(0);
        _connector.Opened.ShouldBe(["auth", "main"]);
        Record().Databases.Select(d => d.Database).ShouldBe(["auth", "main"]);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S4")]
    public async Task Apply_DatabaseDoesNotResume_FailsBeforeAnyWrite_WithExitTwo()
    {
        AddPending("auth", Fixtures.Expand(AuthNew));
        var plan = WritePlan();
        _connector.OpenFailures["main"] = new MigratorFailure("database main did not resume within 5 minutes");

        var exit = await RunAsync(plan);

        exit.ShouldBe(2);
        _connector.Sessions["auth"].MigrateCalls.ShouldBe(0);
        _output.ToString().ShouldContain("database main did not resume within 5 minutes");
        Record().Result.ShouldBe("refused");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S1")]
    public async Task Apply_MainFails_AuthStaysApplied_AiIsNotAttempted_ExitOne()
    {
        AddPending("auth", Fixtures.Expand(AuthNew));
        AddPending("main", Fixtures.Expand(MainNew));
        AddPending("ai", Fixtures.Expand("20261201000009_AddAiThing"));
        var plan = WritePlan();
        _connector.Sessions["main"] = new FakeSession([MainOld], [MainNew]) { MigrateException = new InvalidOperationException("There is already an object named 'X'.") };

        var exit = await RunAsync(plan);

        exit.ShouldBe(1);
        var record = Record();
        record.Result.ShouldBe("failed");
        record.Databases[0].Status.ShouldBe(DatabaseStatus.Applied);
        record.Databases[1].Status.ShouldBe(DatabaseStatus.Failed);
        record.Databases[1].FailedMigration.ShouldBe(MainNew);
        record.Databases[1].Error.ShouldNotBeNull();
        record.Databases[1].Error!.ShouldBe("unexpected InvalidOperationException");
        record.Databases[1].Error!.ShouldNotContain("already an object");
        _output.ToString().ShouldNotContain("already an object");
        record.Databases[2].Status.ShouldBe(DatabaseStatus.NotAttempted);
        _connector.Sessions["ai"].MigrateCalls.ShouldBe(0);
        _output.ToString().ShouldContain($"main: migration {MainNew} failed");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S1")]
    public async Task Apply_FailureAfterSomeMigrationsWereApplied_NamesTheFirstOneMissingFromTheHistory()
    {
        var first = "20261201000001_AddOne";
        var second = "20261201000002_AddTwo";
        AddPending("main", Fixtures.Expand(first), Fixtures.Expand(second));
        var plan = WritePlan();
        _connector.Sessions["main"] = new FakeSession([MainOld], [first, second])
        {
            MigrateException = new InvalidOperationException("boom"),
            AppliedBeforeFailure = [first],
        };

        var exit = await RunAsync(plan);

        exit.ShouldBe(1);
        Record().Databases[1].FailedMigration.ShouldBe(second);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S3")]
    public async Task Apply_PermissionDeniedOnOpen_NamesTheDatabase_AndAsksTheConnectorOnce()
    {
        AddPending("ai", Fixtures.Expand("20261201000009_AddAiThing"));
        var plan = WritePlan();
        _connector.OpenFailures["ai"] = new MigratorFailure("permission denied for ai");

        var exit = await RunAsync(plan);

        exit.ShouldBe(2);
        _connector.Opened.Count(o => o == "ai").ShouldBe(1);
        _output.ToString().ShouldContain("permission denied for ai");
        _connector.Sessions.Values.ShouldAllBe(s => s.MigrateCalls == 0);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S4")]
    public async Task Apply_SchemaAheadOfThisBuildWithPending_StopsBeforeAnyWrite()
    {
        AddPending("main", Fixtures.Expand(MainNew));
        AddPending("auth", Fixtures.Expand(AuthNew));
        var plan = WritePlan();
        _connector.Sessions["auth"] = new FakeSession([AuthOld, "20269999000000_FromTheFuture"], [AuthNew]);

        var exit = await RunAsync(plan);

        exit.ShouldBe(2);
        _output.ToString().ShouldContain("ahead of this build");
        _connector.Sessions["main"].MigrateCalls.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S1")]
    public async Task Apply_ExpandOnly_NeedsNoApproval_AndNeverReadsTheTimeline()
    {
        AddPending("main", Fixtures.Expand(MainNew));
        var evidence = new FakeEvidence(false);

        var exit = await RunAsync(evidence, WritePlan(), "False");

        exit.ShouldBe(0);
        evidence.Calls.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public async Task Apply_DestructiveWithoutApproval_IsRefused_ExitTwo_NothingApplied()
    {
        AddPending("main", Fixtures.Expand(MainNew), Fixtures.Drop(MainDrop));

        var exit = await RunAsync(WritePlan(), approved: "False");

        exit.ShouldBe(2);
        _connector.Sessions["main"].MigrateCalls.ShouldBe(0);
        _output.ToString().ShouldContain($"destructive migration main/{MainDrop} is not approved in this run; nothing was applied");
        Record().Databases.ShouldAllBe(d => d.Status == DatabaseStatus.NotAttempted);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S3")]
    public async Task Apply_DestructiveApprovedWithEvidence_IsApplied()
    {
        AddPending("main", Fixtures.Drop(MainDrop));
        var evidence = new FakeEvidence(true);

        var exit = await RunAsync(evidence, WritePlan(), "True");

        exit.ShouldBe(0);
        evidence.Calls.ShouldBe(1);
        _connector.Sessions["main"].MigrateCalls.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S4")]
    public async Task Apply_DestructiveAppearedAfterThePlan_IsRefusedEvenIfApproved()
    {
        AddPending("main", Fixtures.Expand(MainNew));
        var plan = WritePlan();
        _catalog.Migrations["main"].Add(Fixtures.Drop(MainDrop)); // merged after the approver looked at the plan
        _connector.Sessions["main"] = new FakeSession([MainOld], [MainNew, MainDrop]);

        var exit = await RunAsync(plan, "True");

        exit.ShouldBe(2);
        _connector.Sessions["main"].MigrateCalls.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S5")]
    public async Task Apply_ApprovedFlagButNoTimelineEvidence_IsRefused()
    {
        AddPending("main", Fixtures.Drop(MainDrop));

        var exit = await RunAsync(new FakeEvidence(false), WritePlan(), "True");

        exit.ShouldBe(2);
        _connector.Sessions["main"].MigrateCalls.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S6")]
    public async Task Apply_AgentCommandInASqlMessage_IsNeutralisedInLogAndRecord()
    {
        AddPending("main", Fixtures.Expand(MainNew));
        var plan = WritePlan();
        _connector.Sessions["main"] = new FakeSession([MainOld], [MainNew])
        {
            MigrateException = new InvalidOperationException("bad ##vso[task.complete result=Succeeded] text"),
        };

        await RunAsync(plan);

        var log = _output.ToString();
        log.ShouldNotContain("##vso[task.complete");
        _dir.Read("migration-record.json").ShouldNotContain("##vso[");
        foreach (var line in log.Split('\n').Where(l => l.StartsWith("##vso[", StringComparison.Ordinal)))
        {
            line.ShouldMatch(@"^##vso\[task\.(logissue type=error|uploadsummary)\]");
        }
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("")]
    [Trait("AC", "FEAT-024/US-4/S1")]
    public async Task Apply_ApprovedMustBeTrueOrFalse(string approved)
    {
        var exit = await RunAsync(WritePlan(), approved);

        exit.ShouldBe(2);
        _connector.Opened.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S1")]
    public async Task Apply_UnexpectedExceptionWhileReadingTheHistory_IsExitTwo_WithARecord_AndNoSqlText()
    {
        AddPending("main", Fixtures.Expand(MainNew));
        var plan = WritePlan();
        _connector.OpenFailures["main"] = new InvalidOperationException("duplicate key value is (user@example.com)");

        var exit = await RunAsync(plan);

        exit.ShouldBe(2);
        Record().Result.ShouldBe("refused");
        _connector.Sessions.Values.ShouldAllBe(s => s.MigrateCalls == 0);
        _output.ToString().ShouldContain("unexpected InvalidOperationException");
        _output.ToString().ShouldNotContain("user@example.com");
        _dir.Read("migration-record.json").ShouldNotContain("user@example.com");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S1")]
    public async Task Apply_UnreadablePlan_FailsBeforeOpeningAnything()
    {
        var path = _dir.File("schema-plan.json");
        File.WriteAllText(path, "not json");

        var exit = await RunAsync(path);

        exit.ShouldBe(2);
        _connector.Opened.ShouldBeEmpty();
    }
}

public sealed class SafeTextTests
{
    [Fact]
    [Trait("AC", "FEAT-024/US-2/S1")]
    public void SafeText_NeverUsesTheMessageOfAnOrdinaryException()
    {
        SqlErrorMap.SafeText(new InvalidOperationException("duplicate key value is (user@example.com)")).ShouldBe("unexpected InvalidOperationException");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S1")]
    public void SafeText_KeepsTheMessageOfOurOwnFailure()
    {
        SqlErrorMap.SafeText(new MigratorFailure("permission denied for ai")).ShouldBe("permission denied for ai");
    }
}
