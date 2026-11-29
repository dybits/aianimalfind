using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>
/// FEAT-024 (ADR-0036): the migration stages and steps in azure-pipelines.yml, and the structure of the migration tool's source. Text checks: the YAML cannot be
/// validated offline, so the expressions are pinned exactly (output syntax differs between stage and job level).
/// </summary>
public sealed class MigratorPipelineTests
{
    private const string DestructiveOutput = "dependencies.SchemaPlan.outputs['Plan.planStep.destructive']";
    private const string InPlanResult = "in(dependencies.SchemaPlan.result, 'Succeeded', 'SucceededWithIssues', 'Skipped')";
    private const string ApprovalOrNotNeeded = "or(ne(dependencies.SchemaPlan.outputs['Plan.planStep.destructive'], 'True'), eq(dependencies.SchemaApproval.result, 'Succeeded'))";

    private static string Yaml => RepositoryFiles.Read("azure-pipelines.yml");

    private static Dictionary<string, string> Stages()
    {
        var yaml = Yaml;
        var matches = Regex.Matches(yaml, @"(?m)^\s*- stage: (\w+)\s*$");
        var result = new Dictionary<string, string>();
        for (var i = 0; i < matches.Count; i++)
        {
            var end = i + 1 < matches.Count ? matches[i + 1].Index : yaml.Length;
            result[matches[i].Groups[1].Value] = yaml[matches[i].Index..end];
        }

        return result;
    }

    private static string Rollout() => Regex.Match(Stages()["Deploy"], @"- deployment: Rollout[\s\S]*?- job: Rollback").Value;

    /// <summary>One step of a block: from its first line (a list dash) to the next dash at the same indent.</summary>
    private static string Step(string block, string marker)
    {
        var at = block.IndexOf(marker, StringComparison.Ordinal);
        at.ShouldBeGreaterThan(-1, marker);
        var lineStart = block.LastIndexOf('\n', at) + 1;
        var indent = block.AsSpan(lineStart).Length - block.AsSpan(lineStart).TrimStart(' ').Length;
        var rest = block[(at + marker.Length)..];
        var next = Regex.Match(rest, $"(?m)^ {{{indent}}}- ");
        return next.Success ? block[lineStart..(at + marker.Length + next.Index)] : block[lineStart..];
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S1")]
    public void MigrateConnection_RunsOnlyTheWrapperScript_InModePlanOrApply()
    {
        var yaml = Yaml;

        var uses = Regex.Matches(yaml, @"azureSubscription: sc-aianimalfind-dev-migrate\s*\n\s*scriptType: pscore\s*\n\s*scriptLocation: scriptPath\s*\n\s*scriptPath: (\S+)");
        uses.Count.ShouldBe(2);
        uses.Select(m => m.Groups[1].Value).ShouldAllBe(v => v == "tools/cd/Invoke-Migrator.ps1");

        Step(Stages()["SchemaPlan"], "name: planStep").ShouldContain("MODE: Plan");
        Step(Rollout(), "name: migrateStep").ShouldContain("MODE: Apply");
        // never inside the Rollback job, never in the stage that holds the approval
        Regex.Match(Stages()["Deploy"], @"- job: Rollback[\s\S]*").Value.ShouldNotContain("sc-aianimalfind-dev-migrate");
        Stages()["SchemaApproval"].ShouldNotContain("azureSubscription");
        foreach (var stage in new[] { "CI", "Images", "Changes", "InfraPlan", "InfraApply" })
        {
            Stages()[stage].ShouldNotContain("azureSubscription: sc-aianimalfind-dev-migrate", Case.Sensitive, stage);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S1")]
    public void SchemaPlan_IsReadOnly_RunsInParallelWithImages_AndOnlyWhenADatabaseMustBeMigrated()
    {
        var plan = Stages()["SchemaPlan"];

        Regex.IsMatch(plan, @"dependsOn: Changes\s*\n").ShouldBeTrue();
        plan.ShouldNotContain("Images");
        plan.ShouldContain("ne(dependencies.Changes.outputs['Detect.Areas.migrationDatabases'], '')");
        plan.ShouldContain("succeeded('Changes')");
        plan.ShouldContain("migrationDatabases: $[ stageDependencies.Changes.Detect.outputs['Areas.migrationDatabases'] ]");
        plan.ShouldContain("DATABASES: $(migrationDatabases)");
        plan.ShouldContain("timeoutInMinutes: 15");
        plan.ShouldContain("group: vg-aianimalfind-dev");
        plan.ShouldContain("download: current\n              artifact: schema\n");
        plan.ShouldContain("artifact: schema-plan");
        plan.ShouldContain("OUT_DIR: $(Build.ArtifactStagingDirectory)/schema-plan");
        plan.ShouldContain("useGlobalJson: true");
        plan.ShouldNotContain("MODE: Apply");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void SchemaApproval_IsAnEnvironmentGate_ThatExistsOnlyWhenTheDestructiveOutputIsTrue()
    {
        var gate = Stages()["SchemaApproval"];

        gate.ShouldContain("environment: aianimalfind-dev-schema");
        gate.ShouldContain($"eq({DestructiveOutput}, 'True')");
        gate.ShouldContain("succeeded('SchemaPlan')");
        Regex.IsMatch(gate, @"dependsOn: SchemaPlan\s*\n").ShouldBeTrue();
        gate.ShouldNotContain("azureSubscription");
        gate.ShouldNotContain("checkout: self");
        gate.ShouldNotContain("group:");
        gate.ShouldContain("download: none");
        Regex.Count(gate, @"- (task|pwsh|script|bash|powershell):").ShouldBe(1);
        gate.ShouldContain("schema gate passed for run $env:RUN_ID");
        // the approval is configured on the environment in Azure DevOps (human step H4), never in the file
        gate.ShouldNotContain("ManualValidation");
        gate.ShouldNotContain("approvers", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S3")]
    public void Deploy_NeedsThePlanToHaveRun_AndTheApprovalWheneverTheGateExists_InBothCompileTimeBranches()
    {
        var deploy = Stages()["Deploy"];
        var conditions = Regex.Matches(deploy[..deploy.IndexOf("      jobs:", StringComparison.Ordinal)], @"(?m)^\s*condition: (.*)$").Select(m => m.Groups[1].Value).ToList();

        conditions.Count.ShouldBe(2);
        foreach (var condition in conditions)
        {
            condition.ShouldContain(InPlanResult, Case.Sensitive);
            condition.ShouldContain(ApprovalOrNotNeeded, Case.Sensitive);
            condition.ShouldNotContain("parameters.");
        }

        Regex.IsMatch(deploy, @"dependsOn:\s*\n\s*- Images\s*\n\s*- Changes\s*\n\s*- InfraPlan\s*\n\s*- InfraApply\s*\n\s*- SchemaPlan\s*\n\s*- SchemaApproval\s*\n").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S1")]
    public void Rollout_RunsTheMigrationsAsStepZero_AfterTheProvenanceCheck_BeforeTheApps_AndNothingElseMoved()
    {
        var rollout = Rollout();

        var provenance = rollout.IndexOf("name: provenance", StringComparison.Ordinal);
        var migrate = rollout.IndexOf("name: migrateStep", StringComparison.Ordinal);
        var stepA = rollout.IndexOf("scriptPath: tools/cd/Deploy-ContainerApps.ps1", StringComparison.Ordinal);
        var stepB = rollout.IndexOf("scriptPath: tools/cd/Deploy-FunctionApp.ps1", StringComparison.Ordinal);
        var stepC = rollout.IndexOf("scriptPath: tools/cd/Test-EventGridSubscription.ps1", StringComparison.Ordinal);
        provenance.ShouldBeGreaterThan(0);
        migrate.ShouldBeGreaterThan(provenance);
        stepA.ShouldBeGreaterThan(migrate);
        stepB.ShouldBeGreaterThan(stepA);
        stepC.ShouldBeGreaterThan(stepB);
        rollout.IndexOf("artifact: schema\n", StringComparison.Ordinal).ShouldBeLessThan(migrate);
        rollout.IndexOf("artifact: schema-plan\n", StringComparison.Ordinal).ShouldBeLessThan(migrate);

        var step = Step(rollout, "name: migrateStep");
        step.ShouldContain("timeoutInMinutes: 15");
        step.ShouldContain("condition: and(succeeded(), ne(variables.migrationDatabases, ''))");
        step.ShouldContain("DATABASES: $(migrationDatabases)");
        step.ShouldContain("APPROVED: $(schemaDestructive)");
        step.ShouldContain("PLAN_FILE: $(Pipeline.Workspace)/schema-plan/schema-plan.json");
        step.ShouldContain("RECORD_DIR: $(Build.ArtifactStagingDirectory)/deploy");
        step.ShouldContain("BUILD_ID: $(Build.BuildId)");
        step.ShouldContain("COLLECTION_URI: $(System.CollectionUri)");
        step.ShouldContain("PROJECT_ID: $(System.TeamProjectId)");

        // the job variables come from the right outputs (stage level vs job level syntax is different: pinned exactly)
        rollout.ShouldContain("migrationDatabases: $[ stageDependencies.Changes.Detect.outputs['Areas.migrationDatabases'] ]");
        rollout.ShouldContain("schemaDestructive: $[ stageDependencies.SchemaPlan.Plan.outputs['planStep.destructive'] ]");

        // steps A, B and C keep their conditions: a failed step 0 leaves A and B unrun
        rollout.ShouldContain("condition: and(succeeded(), eq(variables.appChanged, 'True'))");
        rollout.ShouldContain("condition: and(in(variables['Agent.JobStatus'], 'Succeeded', 'SucceededWithIssues'), eq(variables.functionChanged, 'True'))");
        rollout.ShouldContain("condition: and(in(variables['Agent.JobStatus'], 'Succeeded', 'SucceededWithIssues'), eq(variables['functionStep.executed'], 'True'))");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S2")]
    public void Timeouts_RolloutIs65_RollbackStays35_AndTheRollbackJobHasNoMigrationStep()
    {
        var deploy = Stages()["Deploy"];

        Regex.IsMatch(deploy, @"- deployment: Rollout[\s\S]*?timeoutInMinutes: 65").ShouldBeTrue();
        Regex.IsMatch(deploy, @"- job: Rollback[\s\S]*?timeoutInMinutes: 35").ShouldBeTrue();
        var rollback = Regex.Match(deploy, @"- job: Rollback[\s\S]*").Value;
        rollback.ShouldNotContain("Invoke-Migrator");
        rollback.ShouldNotContain("MODE: Apply");
        // the record rides in the artifact the rollback already downloads
        Rollout().ShouldContain("RECORD_DIR: $(Build.ArtifactStagingDirectory)/deploy");
        Rollout().ShouldContain("artifact: deploy-previous");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S1")]
    public void CiBuild_PublishesTheTool_InspectsAndReportsOffline_AndPublishesTheSchemaArtifact()
    {
        var ci = Stages()["CI"];

        Regex.IsMatch(ci, @"- checkout: self\s*\n\s*fetchDepth: 2").ShouldBeTrue();
        ci.ShouldContain("dotnet publish tools/AIAnimalFind.Migrator -c $(BuildConfiguration) --no-restore -o $(Build.BinariesDirectory)/schema/migrator");
        ci.ShouldContain("dotnet restore AIAnimalFind.slnx --locked-mode");
        Regex.Count(ci, @"- pwsh: \./tools/cd/Invoke-Migrator\.ps1").ShouldBe(2);
        var inspect = Step(ci, "displayName: Inspect the migrations (offline, model drift check)");
        var report = Step(ci, "displayName: Report the new migrations of this change");
        inspect.ShouldContain("MODE: Inspect");
        report.ShouldContain("MODE: Report");
        ci.ShouldContain("artifact: schema\n");
        ci.ShouldContain("publish: $(Build.BinariesDirectory)/schema");
        ci.ShouldNotContain("azureSubscription");
        ci.ShouldNotContain("group:");
        ci.ShouldNotContain("AZURE_");
        ci.ShouldNotContain("SYSTEM_ACCESSTOKEN");
        // the report step is ordered before the artifact is published, the tool before both
        ci.IndexOf("dotnet publish tools/AIAnimalFind.Migrator", StringComparison.Ordinal).ShouldBeLessThan(ci.IndexOf("MODE: Inspect", StringComparison.Ordinal));
        ci.IndexOf("MODE: Report", StringComparison.Ordinal).ShouldBeLessThan(ci.IndexOf("artifact: schema\n", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S5")]
    public void TheRunToken_ReachesOnlyTheProvenanceStepAndTheMigrateStep_ThroughEnv()
    {
        var yaml = Yaml;

        Regex.Count(yaml, @"SYSTEM_ACCESSTOKEN").ShouldBe(2);
        Step(Rollout(), "name: provenance").ShouldContain("SYSTEM_ACCESSTOKEN: $(System.AccessToken)");
        Step(Rollout(), "name: migrateStep").ShouldContain("SYSTEM_ACCESSTOKEN: $(System.AccessToken)");
        Regex.IsMatch(yaml, @"System\.AccessToken").ShouldBeTrue();
        Regex.Count(yaml, @"\$\(System\.AccessToken\)").ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S4")]
    public void NoNewVariableGroupSecretOrServiceConnection_BeyondTheMigrateConnection()
    {
        var yaml = Yaml;

        Regex.Matches(yaml, @"azureSubscription: (\S+)").Select(m => m.Groups[1].Value).Distinct().Order().ShouldBe(
            ["sc-aianimalfind-dev", "sc-aianimalfind-dev-infra", "sc-aianimalfind-dev-migrate", "sc-aianimalfind-dev-plan"]);
        Regex.Matches(yaml, @"group: (\S+)").Select(m => m.Groups[1].Value).Distinct().Order().ShouldBe(["vg-aianimalfind-dev", "vg-aianimalfind-dev-infra"]);
        yaml.ShouldNotContain("migrate-password");
        yaml.ShouldNotContain("add-migrator");
    }

    // ---- structure pins on the tool source (text) ----

    private static IEnumerable<(string Name, string Text)> ToolSources() =>
        RepositoryFiles.Files("tools/AIAnimalFind.Migrator", "*.cs")
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(f => (Path.GetFileName(f), File.ReadAllText(f)));

    private static string WithoutComments(string text) =>
        string.Join('\n', text.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal) && !l.TrimStart().StartsWith("///", StringComparison.Ordinal)));

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S4")]
    public void ToolSource_SignsInWithAzureCliCredentialOnly_NoPasswordNoFallbackNoOtherCredential()
    {
        var sources = ToolSources().ToList();
        sources.ShouldNotBeEmpty();
        var all = string.Join('\n', sources.Select(s => WithoutComments(s.Text)));

        all.ShouldContain("new AzureCliCredential()");
        foreach (var forbidden in new[] { "DefaultAzureCredential", "ChainedTokenCredential", "ManagedIdentityCredential", "ClientSecretCredential", "InteractiveBrowserCredential", "EnvironmentCredential", "Password=", "Pwd=", "User ID=", "Integrated Security" })
        {
            all.ShouldNotContain(forbidden, Case.Sensitive, forbidden);
        }

        Regex.Count(all, @"AzureCliCredential").ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S2")]
    public void ToolSource_GuardsPlanAndApplyWithTfBuild_FollowsNoRedirect_AndPrintsNoTokenOrHeader()
    {
        var sources = ToolSources().ToList();
        var all = string.Join('\n', sources.Select(s => WithoutComments(s.Text)));

        all.ShouldContain("\"TF_BUILD\"");
        all.ShouldContain("runs only inside Azure Pipelines");
        all.ShouldContain("AllowAutoRedirect = false");
        // nothing prints a token, header or connection string: no Console output call outside the log helper and the entry point, and no log call names them
        foreach (var (name, text) in sources.Where(s => s.Name is not ("ToolLog.cs" or "Program.cs")))
        {
            Regex.IsMatch(WithoutComments(text), @"Console\.(Write|Error|Out)").ShouldBeFalse($"{name} must print only through ToolLog");
        }

        Regex.IsMatch(all, @"_log\.\w+\([^;]*(token|Authorization|connectionString|ConnectionString)", RegexOptions.IgnoreCase).ShouldBeFalse();
        // the token request exists only inside the connection callback and is not stored in a field
        Regex.Count(all, @"GetTokenAsync").ShouldBe(1);
        Regex.Count(all, @"token\.Token\b").ShouldBe(1); // the Entra token goes straight into the SqlAuthenticationToken, nowhere else
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S1")]
    public void ToolProject_ReferencesTheThreeInfrastructureProjectsOnly_NoApiFunctionsOrApplication()
    {
        var project = RepositoryFiles.Read("tools/AIAnimalFind.Migrator/AIAnimalFind.Migrator.csproj");

        Regex.Matches(project, @"ProjectReference Include=""([^""]+)""").Select(m => Path.GetFileNameWithoutExtension(m.Groups[1].Value.Replace('\\', '/'))).Order().ShouldBe(
            ["AiAnalysis.Infrastructure", "Auth.Infrastructure", "Main.Infrastructure"]);
        project.ShouldContain("<IsPublishable>true</IsPublishable>");
        project.ShouldContain("<IsPackable>false</IsPackable>");
        RepositoryFiles.Read("AIAnimalFind.slnx").ShouldContain("tools/AIAnimalFind.Migrator/AIAnimalFind.Migrator.csproj");
        RepositoryFiles.Read("AIAnimalFind.slnx").ShouldContain("tests/AIAnimalFind.Migrator.UnitTests/AIAnimalFind.Migrator.UnitTests.csproj");
    }
}
