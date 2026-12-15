using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>FEAT-024: change detection for the migration step, the schema line of the rollback summary and the migrator wrapper script.</summary>
public sealed class MigratorScriptsTests
{
    private sealed record DatabaseCase(string Name, string[] Files, string Reason, string RedeployTag, string RedeployFunctionBuild, string Expected);

    private static readonly DatabaseCase[] _databaseCases =
    [
        new("main only", ["src/Services/Main/Main.Api/Program.cs"], "IndividualCI", "", "", "auth,main"),
        new("auth only", ["src/Services/Auth/Auth.Api/Program.cs"], "IndividualCI", "", "", "auth,main"),
        new("aianalysis only", ["src/Services/AiAnalysis/AiAnalysis.Domain/X.cs"], "IndividualCI", "", "", "ai"),
        new("main and aianalysis", ["src/Services/Main/Main.Api/Program.cs", "src/Services/AiAnalysis/AiAnalysis.Functions/Program.cs"], "IndividualCI", "", "", "auth,main,ai"),
        new("contracts only", ["src/BuildingBlocks/Contracts/ListingStateV1.cs"], "IndividualCI", "", "", "auth,main,ai"),
        new("packages props", ["Directory.Packages.props"], "IndividualCI", "", "", "auth,main,ai"),
        new("tests only", ["tests/Foo/BarTests.cs"], "IndividualCI", "", "", ""),
        new("docs only", ["docs/features/x.md", "README.md"], "IndividualCI", "", "", ""),
        new("infra only", ["infra/main.bicep"], "IndividualCI", "", "", ""),
        new("migrator tool only", ["tools/AIAnimalFind.Migrator/Program.cs"], "IndividualCI", "", "", ""),
        new("manual app redeploy", [], "Manual", "123", "", ""),
        new("manual function redeploy", [], "Manual", "", "77", ""),
        new("manual both redeploys", [], "Manual", "123", "77", ""),
        new("manual function redeploy ignores source files", ["src/Services/Main/Main.Api/Program.cs"], "Manual", "", "77", ""),
        new("pull request", ["src/Services/Main/Main.Api/Program.cs", "src/Services/AiAnalysis/A.cs"], "PullRequest", "", "", ""),
        new("windows separators", ["src\\Services\\Main\\Main.Api\\Program.cs"], "IndividualCI", "", "", "auth,main"),
        new("empty", [], "IndividualCI", "", "", ""),
    ];

    private static (int ExitCode, string Stdout, string Stderr) DryRun(string mode, string extraEnv = "", string? input = null)
    {
        var script = $"$env:MODE='{mode}'; $env:SCHEMA_DIR='schema'; $env:OUT_DIR='out'; $env:DATABASES='auth,main'; $env:NAME_SUFFIX='dev-sdc3'; "
            + "$env:PLAN_FILE='schema-plan.json'; $env:APPROVED='False'; " + extraEnv
            + " & ./tools/cd/Invoke-Migrator.ps1 -DryRun; exit $LASTEXITCODE";
        return PwshRunner.Run(script, input);
    }

    /// <summary>Script text without comments (comments may name what is forbidden).</summary>
    private static string Script(string name)
    {
        var text = Regex.Replace(RepositoryFiles.Read("tools/cd/" + name), @"<#.*?#>", string.Empty, RegexOptions.Singleline);
        return string.Join('\n', text.Split('\n').Where(l => !l.TrimStart().StartsWith('#')));
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S6")]
    public void GetChangedAreas_NamesTheDatabasesTheRunMustMigrate_PerCaseTable()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var results = PwshRunner.RunCases(
            "(Get-ChangedAreas -Files @($c.files) -Reason $c.reason -RedeployTag $c.tag -RedeployFunctionBuild $c.build).MigrationDatabases",
            _databaseCases.Select(c => (object)new { files = c.Files, reason = c.Reason, tag = c.RedeployTag, build = c.RedeployFunctionBuild }));

        for (var i = 0; i < _databaseCases.Length; i++)
        {
            results[i].GetProperty("ok").GetBoolean().ShouldBeTrue(_databaseCases[i].Name);
            results[i].GetProperty("value").GetString().ShouldBe(_databaseCases[i].Expected, _databaseCases[i].Name);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S1")]
    public void GetChangedAreas_FlagsAChangedMigratorTool_ForTheApprover_ButNotItsTests()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var cases = new (string[] Files, bool Expected)[]
        {
            (["tools/AIAnimalFind.Migrator/Classification/MigrationClassifier.cs"], true),
            (["tools\\AIAnimalFind.Migrator\\Program.cs"], true),
            (["tests/AIAnimalFind.Migrator.UnitTests/X.cs"], false),
            (["tools/AIAnimalFind.MigratorX/X.cs", "mytools/AIAnimalFind.Migrator/X.cs"], false),
        };
        var r = PwshRunner.RunCases("(Get-ChangedAreas -Files @($c.files) -Reason 'IndividualCI').PipelineChanged", cases.Select(c => (object)new { files = c.Files }));

        for (var i = 0; i < cases.Length; i++)
        {
            r[i].GetProperty("value").GetBoolean().ShouldBe(cases[i].Expected, string.Join(",", cases[i].Files));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S2")]
    public void SchemaRollbackLine_NamesTheAppliedIds_OrSaysNothingWasApplied()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        // Fixtures are ordered so the JSON is stable (run 55: an unordered hashtable made a test flaky).
        var applied = new
        {
            databases = new object[]
            {
                new { database = "auth", applied = Array.Empty<string>(), status = "up-to-date" },
                new { database = "main", applied = new[] { "20261201000001_AddMainThing", "20261201000002_AddOther" }, status = "applied" },
                new { database = "ai", applied = new[] { "20261201000003_AddAiThing" }, status = "applied" },
            },
        };
        var none = new { databases = new object[] { new { database = "auth", applied = Array.Empty<string>(), status = "up-to-date" } } };
        var injected = new
        {
            databases = new object[]
            {
                new { database = "main", applied = new[] { "##vso[task.complete result=Failed]", "2026120100000_TooShort", "20261201000001_Fine", "20261201000002_Bad Name;rm" }, status = "applied" },
            },
        };
        var cases = new object[] { applied, none, injected, new { }, new { databases = "nonsense" } };

        var r = PwshRunner.RunCases("Get-SchemaRollbackLine -Record $c", cases);

        r[0].GetProperty("value").GetString().ShouldBe(
            "Schema: not rolled back (BR-3); applied in this run: 20261201000001_AddMainThing, 20261201000002_AddOther, 20261201000003_AddAiThing");
        r[1].GetProperty("value").GetString().ShouldBe("Schema: no migration was applied in this run");
        r[2].GetProperty("value").GetString().ShouldBe("Schema: not rolled back (BR-3); applied in this run: 20261201000001_Fine");
        r[3].GetProperty("value").GetString().ShouldBe("Schema: no migration was applied in this run");
        r[4].GetProperty("value").GetString().ShouldBe("Schema: no migration was applied in this run");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S2")]
    public void WriteRollbackOutcome_AddsTheSchemaLine_FromTheMigrationRecord_AndOnlyWhenOneExists()
    {
        var text = Script("Write-RollbackOutcome.ps1");

        text.ShouldContain("Get-SchemaRollbackLine");
        text.ShouldContain("'migration-record.json'");
        text.IndexOf("Get-SchemaRollbackLine", StringComparison.Ordinal).ShouldBeLessThan(text.IndexOf("rollback-summary.md", StringComparison.Ordinal));
        text.ShouldContain("Test-Path -LiteralPath $migrationRecord");
    }

    [Theory]
    [InlineData("Inspect")]
    [InlineData("Report")]
    [InlineData("Plan")]
    [InlineData("Apply")]
    [Trait("AC", "FEAT-024/US-1/S1")]
    public void DryRun_PrintsThePlan_ForEachMode_WithoutCallingAnything(string mode)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var result = DryRun(mode);

        result.ExitCode.ShouldBe(0, result.Stdout + result.Stderr);
        result.Stdout.ShouldContain($"plan: mode={mode}");
        result.Stdout.ShouldContain("plan: dotnet ");
        result.Stdout.ShouldContain(mode.ToLowerInvariant() + " ...");
        result.Stdout.ShouldNotContain("##vso[task.setvariable");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S1")]
    public void DryRun_Apply_StatesThatTheGateRunsBeforeAnyWrite_AndNothingIsWrittenYet()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var result = DryRun("Apply", "$env:APPROVED='True';");

        result.ExitCode.ShouldBe(0);
        var lines = result.Stdout.Split('\n').Select(l => l.Trim()).ToList();
        var open = lines.FindIndex(l => l.Contains("nothing is written yet", StringComparison.Ordinal));
        var gate = lines.FindIndex(l => l.Contains("gate before any write", StringComparison.Ordinal));
        var apply = lines.FindIndex(l => l.Contains("apply per database in the order auth, main, ai", StringComparison.Ordinal));
        open.ShouldBeGreaterThan(-1);
        gate.ShouldBeGreaterThan(open);
        apply.ShouldBeGreaterThan(gate);
        lines[gate].ShouldContain("APPROVED=True");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S1")]
    public void DryRun_Plan_ListsTheRequestedDatabases()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var result = DryRun("Plan", "$env:DATABASES='ai';");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldContain("open databases ai ");
    }

    [Theory]
    [InlineData("Destroy")]
    [InlineData("apply")]
    [InlineData("")]
    [Trait("AC", "FEAT-024/US-1/S1")]
    public void DryRun_RejectsAnInvalidMode_WithExitCode2(string mode)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var result = DryRun(mode);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldNotContain("plan:");
    }

    [Theory]
    [InlineData("$env:DATABASES=$env:CD_TEST_INPUT;", "main;rm -rf")]
    [InlineData("$env:DATABASES=$env:CD_TEST_INPUT;", "billing")]
    [InlineData("$env:DATABASES=$env:CD_TEST_INPUT;", "main,,ai")]
    [InlineData("$env:DATABASES=$env:CD_TEST_INPUT;", "")]
    [InlineData("$env:NAME_SUFFIX=$env:CD_TEST_INPUT;", "Dev;x")]
    [InlineData("$env:NAME_SUFFIX=$env:CD_TEST_INPUT;", "dev-sdc3-extra")]
    [InlineData("$env:NAME_SUFFIX=$env:CD_TEST_INPUT;", "")]
    [InlineData("$env:APPROVED=$env:CD_TEST_INPUT;", "yes")]
    [InlineData("$env:APPROVED=$env:CD_TEST_INPUT;", "true")]
    [InlineData("$env:APPROVED=$env:CD_TEST_INPUT;", "")]
    [InlineData("$env:SCHEMA_DIR=$env:CD_TEST_INPUT;", "")]
    [InlineData("$env:PLAN_FILE=$env:CD_TEST_INPUT;", "")]
    [Trait("AC", "FEAT-024/US-1/S1")]
    public void DryRun_Apply_RejectsAnInvalidInput_WithExitCode2(string assignment, string value)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var result = DryRun("Apply", assignment, value);

        result.ExitCode.ShouldBe(2, result.Stdout);
        result.Stdout.ShouldNotContain("plan:");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S4")]
    public void InvokeMigrator_ReadsOnlyTheEnvironment_NeverEvaluatesText_AndNeverTouchesAzureOrTheFirewall()
    {
        var text = Script("Invoke-Migrator.ps1");

        foreach (var variable in new[] { "MODE", "SCHEMA_DIR", "OUT_DIR", "DATABASES", "NAME_SUFFIX", "PLAN_FILE", "APPROVED", "RECORD_DIR" })
        {
            text.ShouldContain("$env:" + variable);
        }

        Regex.IsMatch(text, @"(?i)\bInvoke-Expression\b|\biex\b").ShouldBeFalse();
        foreach (var forbidden in new[] { "Write-Host", "Invoke-WebRequest", "Invoke-RestMethod", "--password", "DefaultAzureCredential", "az sql", "firewall", "SYSTEM_ACCESSTOKEN", "Authorization", "Bearer", "accesstoken" })
        {
            text.ShouldNotContain(forbidden, Case.Insensitive, forbidden);
        }

        Regex.IsMatch(text, @"(?m)^\s*(&\s*)?az\s|&\s*az\b").ShouldBeFalse("the wrapper never calls az");
        text.ShouldContain("& dotnet @arguments");
        text.ShouldContain("exit $LASTEXITCODE");
        Regex.Count(text, @"\$\(").ShouldBeLessThan(10); // sub-expressions only inside PowerShell strings, never to run text
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S1")]
    public void InvokeMigrator_ReportMode_ListsOnlyAddedFiles_AndToleratesNoParentCommit()
    {
        var text = Script("Invoke-Migrator.ps1");

        text.ShouldContain("git rev-parse --verify --quiet 'HEAD^1'");
        text.ShouldContain("git diff --name-only --diff-filter=A 'HEAD^1' 'HEAD'");
        text.ShouldContain("'added-files.txt'");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S1")]
    public void InvokeMigrator_IsOneOfTheScannedScripts_ThatDotSourceTheLibrary()
    {
        RepositoryFiles.Read("tools/cd/Invoke-Migrator.ps1").ShouldContain(". (Join-Path $PSScriptRoot 'CdCommon.ps1')");
        File.Exists(Path.Combine(RepositoryFiles.Root, "tools/cd/Invoke-Migrator.ps1")).ShouldBeTrue();
    }
}
