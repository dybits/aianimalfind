using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>Structure of the continuous deployment stages in azure-pipelines.yml (FEAT-020 T10). Text checks: the YAML cannot be validated offline.</summary>
public sealed class PipelineContinuousDeploymentTests
{
    private const string SwitchLine = "${{ if eq(variables.ContinuousDeployment, 'true') }}:";
    private const string MainOnly = "eq(variables['Build.SourceBranch'], 'refs/heads/main')";
    private const string NotPullRequest = "ne(variables['Build.Reason'], 'PullRequest')";

    private static string Yaml => RepositoryFiles.Read("azure-pipelines.yml").Replace("\r\n", "\n", StringComparison.Ordinal);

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

    private static readonly string[] _cdStages = ["Changes", "InfraPlan", "InfraApply", "SchemaPlan", "SchemaApproval", "Deploy"];

    [Fact]
    [Trait("AC", "FEAT-020/US-1/S7")]
    public void Switch_IsCommittedOn_AndEveryCdStageIsCompiledInOnlyWhenItIsOn()
    {
        // On since the instance-3 wiring (INFRA-021..024, runbook 4a, 2026-12-15); a move to a new subscription turns it off again (runbook phase 1 step 3).
        Regex.IsMatch(Yaml, @"(?m)^  ContinuousDeployment: 'true'$").ShouldBeTrue();

        var switchAt = Yaml.IndexOf(SwitchLine, StringComparison.Ordinal);
        switchAt.ShouldBeGreaterThan(0);
        foreach (var stage in _cdStages)
        {
            Yaml.IndexOf($"- stage: {stage}", StringComparison.Ordinal).ShouldBeGreaterThan(switchAt, stage);
        }

        // With the switch off nothing may reference the three CD connections, the environment or the variable groups outside the guarded part.
        var before = Yaml[..switchAt];
        foreach (var token in new[] { "sc-aianimalfind-dev-plan", "sc-aianimalfind-dev-infra", "environment: aianimalfind-dev", "vg-aianimalfind-dev" })
        {
            before.ShouldNotContain(token);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-1/S6")]
    public void EveryCdStage_RunsOnMainOnly_AndNeverOnAPullRequest()
    {
        var stages = Stages();

        foreach (var name in _cdStages.Prepend("Images"))
        {
            stages[name].ShouldContain(MainOnly, Case.Sensitive, name);
            stages[name].ShouldContain(NotPullRequest, Case.Sensitive, name);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-5/S8")]
    public void ServiceConnections_AreUsedOnlyByTheirOwnStage()
    {
        var stages = Stages();

        foreach (var (name, block) in stages)
        {
            // FEAT-023: the read-only plan identity is also used (only) by the Event Grid check inside the Deploy stage, see the test below.
            var plan = block.Contains("azureSubscription: sc-aianimalfind-dev-plan", StringComparison.Ordinal);
            var infra = block.Contains("azureSubscription: sc-aianimalfind-dev-infra", StringComparison.Ordinal);
            var rollout = Regex.IsMatch(block, @"azureSubscription: sc-aianimalfind-dev\s*$", RegexOptions.Multiline);
            plan.ShouldBe(name is "InfraPlan" or "Deploy", $"{name}: plan connection");
            infra.ShouldBe(name == "InfraApply", $"{name}: infra connection");
            rollout.ShouldBe(name is "Images" or "Deploy", $"{name}: rollout connection");
            // FEAT-024: the migration identity is used by the schema plan and by step 0 of the rollout, nowhere else (never CI, Images, Changes, the infra stages or the gate)
            var migrate = block.Contains("azureSubscription: sc-aianimalfind-dev-migrate", StringComparison.Ordinal);
            migrate.ShouldBe(name is "SchemaPlan" or "Deploy", $"{name}: migrate connection");
        }

        Regex.Count(Yaml, @"azureSubscription: sc-aianimalfind-dev-plan").ShouldBe(3); // the what-if, step C and the rollback re-check
        Regex.Count(Yaml, @"azureSubscription: sc-aianimalfind-dev-infra").ShouldBe(1);
        Regex.Count(Yaml, @"azureSubscription: sc-aianimalfind-dev-migrate").ShouldBe(2); // the schema plan and step 0 of the rollout
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-5/S3")]
    public void PlanConnection_InsideTheDeployStage_RunsOnlyTheReadOnlyEventGridCheck()
    {
        var deploy = Stages()["Deploy"];

        var uses = Regex.Matches(deploy, @"azureSubscription: sc-aianimalfind-dev-plan\s*\n\s*scriptType: \w+\s*\n\s*scriptLocation: scriptPath\s*\n\s*scriptPath: (\S+)");
        uses.Count.ShouldBe(2);
        uses.Select(m => m.Groups[1].Value).ShouldAllBe(v => v == "tools/cd/Test-EventGridSubscription.ps1");
        // the infra identity stays confined to InfraApply and the deploy identity never runs the Event Grid check
        deploy.ShouldNotContain("sc-aianimalfind-dev-infra");
        Regex.IsMatch(deploy, @"azureSubscription: sc-aianimalfind-dev\s*\n\s*scriptType: \w+\s*\n\s*scriptLocation: scriptPath\s*\n\s*scriptPath: tools/cd/Test-EventGridSubscription").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-5/S3")]
    public void InfraApply_IsTheOnlyPlaceThatAppliesInfrastructure_AndPlanUsesTheNoRbacValidation()
    {
        var stages = Stages();

        Regex.Count(Yaml, @"az deployment sub create").ShouldBe(1);
        stages["InfraApply"].ShouldContain("az deployment sub create");
        Regex.Count(Yaml, @"--validation-level ProviderNoRbac").ShouldBe(2); // json + text what-if, both in the plan stage
        stages["InfraPlan"].ShouldContain("--validation-level ProviderNoRbac");
        stages["InfraApply"].ShouldNotContain("ProviderNoRbac");
        stages["InfraApply"].ShouldContain("Compare-WhatIf.ps1 -Mode Compare");
        stages["InfraPlan"].ShouldContain("publish: $(Build.ArtifactStagingDirectory)");
        stages["InfraPlan"].ShouldContain("artifact: infra-whatif");
        stages["InfraPlan"].ShouldContain("pipelineChanged: $[ stageDependencies.Changes.Detect.outputs['Areas.pipelineChanged'] ]");
        stages["InfraPlan"].ShouldContain("PIPELINE_CHANGED: $(pipelineChanged)");
        stages["InfraPlan"].ShouldContain("Review those files before approving");
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-5/S4")]
    public void ApplyAndRollout_AreDeploymentJobsOnTheEnvironment_WithTheDocumentedTimeouts_AndRunLatestLock()
    {
        var stages = Stages();

        Yaml.ShouldContain("lockBehavior: runLatest");
        Regex.IsMatch(stages["InfraApply"], @"- deployment: Apply[\s\S]*?timeoutInMinutes: 40[\s\S]*?environment: aianimalfind-dev").ShouldBeTrue();
        Regex.IsMatch(stages["Deploy"], @"- deployment: Rollout[\s\S]*?timeoutInMinutes: 65[\s\S]*?environment: aianimalfind-dev").ShouldBeTrue(); // FEAT-024: 50 + step 0 (15)
        Regex.IsMatch(stages["InfraPlan"], @"- job: Plan[\s\S]*?timeoutInMinutes: 15").ShouldBeTrue();
        Regex.IsMatch(stages["Deploy"], @"- job: Rollback[\s\S]*?timeoutInMinutes: 35").ShouldBeTrue();
        Regex.Count(Yaml, @"(?m)environment: aianimalfind-dev\s*$").ShouldBe(2);
        Regex.Count(Yaml, @"(?m)environment: aianimalfind-dev-schema\s*$").ShouldBe(1); // FEAT-024: the gate, a separate environment without the exclusive lock
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-3/S2")]
    public void Rollback_RunsAfterAFailedOrCancelledRollout_AndDownloadsThePreviousState()
    {
        var rollback = Regex.Match(Stages()["Deploy"], @"- job: Rollback[\s\S]*").Value;

        rollback.ShouldContain("always()");
        rollback.ShouldContain("'Failed'");
        rollback.ShouldContain("'Canceled'");
        rollback.ShouldContain("dependencies.Rollout.result");
        rollback.ShouldContain("artifact: deploy-previous");
        rollback.ShouldContain("MODE: Rollback");
        rollback.ShouldContain("artifact: rollback-record"); // the rollback outcome is kept
        rollback.ShouldContain("azureSubscription: sc-aianimalfind-dev");
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-4/S1")]
    [Trait("AC", "FEAT-023/US-4/S2")]
    public void Rollback_PutsTheFunctionBackFirst_ThenTheApps_EvenWhenTheFunctionRollbackFailed_ThenChecksEventGridAndNamesTheOutcome()
    {
        var rollback = Regex.Match(Stages()["Deploy"], @"- job: Rollback[\s\S]*").Value;

        var function = rollback.IndexOf("scriptPath: tools/cd/Deploy-FunctionApp.ps1", StringComparison.Ordinal);
        var apps = rollback.IndexOf("scriptPath: tools/cd/Deploy-ContainerApps.ps1", StringComparison.Ordinal);
        var eventGrid = rollback.IndexOf("scriptPath: tools/cd/Test-EventGridSubscription.ps1", StringComparison.Ordinal);
        var outcome = rollback.IndexOf("./tools/cd/Write-RollbackOutcome.ps1", StringComparison.Ordinal);
        var publish = rollback.IndexOf("artifact: rollback-record", StringComparison.Ordinal);
        function.ShouldBeGreaterThan(0);
        apps.ShouldBeGreaterThan(function);
        eventGrid.ShouldBeGreaterThan(apps);
        outcome.ShouldBeGreaterThan(eventGrid);
        publish.ShouldBeGreaterThan(outcome);

        // Q2: the function step may fail without stopping anything; the apps step does not depend on it
        var functionStep = rollback[rollback.IndexOf("name: fnRollback", StringComparison.Ordinal)..apps];
        functionStep.ShouldContain("continueOnError: true");
        functionStep.ShouldContain("MODE: Rollback");
        var appsStep = rollback[rollback.IndexOf("name: appsRollback", StringComparison.Ordinal)..eventGrid];
        appsStep.ShouldContain("condition: always()");
        appsStep.ShouldNotContain("fnRollback");
        appsStep.ShouldNotContain("succeeded()");

        // the outcome step turns the run red; it reads the three step results and the downloaded records
        var outcomeStep = rollback[outcome..publish];
        outcomeStep.ShouldContain("condition: always()");
        foreach (var variable in new[] { "FUNCTION_STEP: $(fnRollback.result)", "APPS_STEP: $(appsRollback.result)", "EVENTGRID_STEP: $(eventGridRecheck.result)", "PREVIOUS_DIR" })
        {
            outcomeStep.ShouldContain(variable);
        }

        RepositoryFiles.Read("tools/cd/Write-RollbackOutcome.ps1").ShouldContain("task.logissue type=error");
        RepositoryFiles.Read("tools/cd/CdCommon.ps1").ShouldContain("ROLLBACK FAILED");
        RepositoryFiles.Read("tools/cd/CdCommon.ps1").ShouldContain("ROLLBACK INCOMPLETE");
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-2/S1")]
    public void Rollout_RunsTheAppsThenTheFunctionThenTheEventGridCheck_AndStepsBAndCUseTheJobStatusNotABareSucceeded()
    {
        var rollout = Regex.Match(Stages()["Deploy"], @"- deployment: Rollout[\s\S]*?- job: Rollback").Value;

        var a = rollout.IndexOf("scriptPath: tools/cd/Deploy-ContainerApps.ps1", StringComparison.Ordinal);
        var b = rollout.IndexOf("scriptPath: tools/cd/Deploy-FunctionApp.ps1", StringComparison.Ordinal);
        var c = rollout.IndexOf("scriptPath: tools/cd/Test-EventGridSubscription.ps1", StringComparison.Ordinal);
        var publish = rollout.IndexOf("artifact: deploy-previous", StringComparison.Ordinal);
        a.ShouldBeGreaterThan(0);
        b.ShouldBeGreaterThan(a);
        c.ShouldBeGreaterThan(b);
        publish.ShouldBeGreaterThan(c);

        // SEC-023-09: a refused provenance check stops the app rollout too.
        rollout.ShouldContain("condition: and(succeeded(), eq(variables.appChanged, 'True'))");
        rollout.ShouldContain("condition: and(in(variables['Agent.JobStatus'], 'Succeeded', 'SucceededWithIssues'), eq(variables.functionChanged, 'True'))");
        rollout.ShouldContain("condition: and(in(variables['Agent.JobStatus'], 'Succeeded', 'SucceededWithIssues'), eq(variables['functionStep.executed'], 'True'))");
        rollout.ShouldContain("name: functionStep");
        rollout.ShouldNotContain("condition: succeeded()");
        rollout.ShouldContain("functionChanged: $[ stageDependencies.Changes.Detect.outputs['Areas.functionChanged'] ]");
        rollout.ShouldContain("appChanged: $[ stageDependencies.Changes.Detect.outputs['Areas.appChanged'] ]");
        // the published artifact (always) keeps the previous state of both
        rollout[publish..].ShouldContain("condition: always()");
        // one deployment job holds the lock: no second deployment job on the environment
        Regex.Count(Stages()["Deploy"], @"- deployment:").ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-8/S1")]
    public void TheOnlyArtifactDownloadFromAnotherRun_IsThisPipelinesFunctionPackage_ChosenAtCompileTime()
    {
        var yaml = Yaml;

        Regex.Count(yaml, @"DownloadPipelineArtifact@2").ShouldBe(1);
        var block = yaml[yaml.IndexOf("DownloadPipelineArtifact@2", StringComparison.Ordinal)..];
        block = block[..block.IndexOf("- ${{ else }}:", StringComparison.Ordinal)];
        block.ShouldContain("source: specific");
        block.ShouldContain("pipeline: $(System.DefinitionId)");
        block.ShouldContain("project: $(System.TeamProjectId)");
        block.ShouldContain("runVersion: specific");
        block.ShouldContain("runId: ${{ parameters.redeployFunctionBuild }}");
        block.ShouldContain("artifact: function-package");
        yaml.ShouldContain("- ${{ if ne(parameters.redeployFunctionBuild, '') }}:");
        Regex.IsMatch(yaml, @"download: current\s*\n\s*artifact: function-package").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-1/S4")]
    [Trait("AC", "FEAT-023/US-2/S1")]
    public void Deploy_WaitsForTheInfraApply_AndRunsOnAppOrFunctionChangesOrARedeployParameter()
    {
        var deploy = Stages()["Deploy"];
        var conditions = Regex.Matches(deploy[..deploy.IndexOf("      jobs:", StringComparison.Ordinal)], @"(?m)^\s*condition: (.*)$").Select(m => m.Groups[1].Value).ToList();
        conditions.Count.ShouldBe(2); // compile-time choice: with and without a redeploy parameter
        var condition = conditions[1];

        // redeployTag is never pasted into a runtime expression (a quote in the value could alter it)
        conditions.ShouldAllBe(c => !c.Contains("parameters.", StringComparison.Ordinal));
        deploy.ShouldContain("${{ if or(ne(parameters.redeployTag, ''), ne(parameters.redeployFunctionBuild, '')) }}:");
        conditions[0].ShouldEndWith(", true)");
        conditions.ShouldAllBe(c => c.Contains("in(dependencies.InfraPlan.result", StringComparison.Ordinal));

        condition.ShouldContain("appChanged");
        condition.ShouldContain("or(eq(dependencies.Changes.outputs['Detect.Areas.appChanged'], 'True'), eq(dependencies.Changes.outputs['Detect.Areas.functionChanged'], 'True'))");
        condition.ShouldContain("dependencies.InfraApply.result");
        condition.ShouldContain("'Skipped'");
        // A failed infra plan (InfraApply is then skipped) must never roll the apps out.
        condition.ShouldContain("in(dependencies.InfraPlan.result, 'Succeeded', 'SucceededWithIssues', 'Skipped')");
        condition.ShouldContain("succeeded('Images')");
        Regex.IsMatch(Stages()["Deploy"], @"dependsOn:\s*\n\s*- Images\s*\n\s*- Changes\s*\n\s*- InfraPlan\s*\n\s*- InfraApply").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-7/S1")]
    public void Parameters_AreTypedAndReachScriptsThroughEnvOnly()
    {
        var yaml = Yaml;

        Regex.IsMatch(yaml, @"- name: redeployTag\s*\n\s*type: string\s*\n\s*default: ''").ShouldBeTrue();
        Regex.IsMatch(yaml, @"- name: redeployFunctionBuild\s*\n\s*type: string\s*\n\s*default: ''").ShouldBeTrue();
        Regex.IsMatch(yaml, @"- name: forceInfra\s*\n\s*type: boolean\s*\n\s*default: false").ShouldBeTrue();

        // No inline script text may contain a parameter or a variable macro: values come from env: only.
        foreach (Match script in Regex.Matches(string.Join("\n", _cdStages.Select(n => Stages()[n])), @"(?<ind>[ ]+)inlineScript: \|\n((?:\k<ind>[ ]{2}.*\n|\n)+)"))
        {
            script.Groups[1].Value.ShouldNotContain("${{");
            script.Groups[1].Value.ShouldNotContain("$(");
        }

        Regex.IsMatch(yaml, @"(?m)^\s*(REDEPLOY_TAG|FORCE_INFRA|TARGET_TAG|REDEPLOY_FUNCTION_BUILD|TARGET_BUILD_ID): \$\{\{ parameters\.").ShouldBeTrue();
        foreach (var variable in new[] { "REDEPLOY_FUNCTION_BUILD", "TARGET_BUILD_ID" })
        {
            Regex.IsMatch(yaml, $@"(?m)^\s*{variable}: \$\{{\{{ parameters\.redeployFunctionBuild \}}\}}\s*$").ShouldBeTrue(variable);
        }

        // the parameter value appears only in env (Changes, provenance check, step B) and as the artifact run id
        Regex.Count(yaml, @"\$\{\{ parameters\.redeployFunctionBuild \}\}").ShouldBe(4);
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-6/S2")]
    public void Pipeline_HoldsNoSecret_NoLatestTag_AndNeverExposesTheServicePrincipal()
    {
        var yaml = Yaml;

        Regex.IsMatch(yaml, @"(?i)password\s*[:=]\s*\S|\bpat\b\s*[:=]|accountkey|client_?secret").ShouldBeFalse();
        yaml.ShouldNotContain(":latest");
        yaml.ShouldNotContain("addSpnToEnvironment: true");
        yaml.ShouldNotContain("addSpnToEnvironment");
        Regex.IsMatch(yaml, @"(?i)\$\(\w*(secret|password|token|key)\w*\)").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-5/S1")]
    public void Ci_CompilesBothTemplatesAndBothParameterFiles_Offline()
    {
        var ci = Stages()["CI"];

        ci.ShouldContain("az bicep build --file infra/main.bicep");
        ci.ShouldContain("az bicep build --file infra/pipeline-access.bicep");
        ci.ShouldContain("az bicep build-params --file infra/env/dev.bicepparam");
        ci.ShouldContain("az bicep build-params --file infra/env/dev.pipeline-access.bicepparam");
        ci.ShouldContain("AAF_IMAGE_TAG: placeholder");
        ci.ShouldNotContain("azureSubscription");
        ci.ShouldNotContain("|| true");
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-1/S4")]
    public void Changes_ChecksOutTwoCommits_AndUsesNoServiceConnection()
    {
        var changes = Stages()["Changes"];

        Regex.IsMatch(changes, @"checkout: self\s*\n\s*fetchDepth: 2").ShouldBeTrue();
        changes.ShouldContain("./tools/cd/Get-ChangedAreas.ps1");
        changes.ShouldContain("name: Areas");
        changes.ShouldContain("REDEPLOY_FUNCTION_BUILD: ${{ parameters.redeployFunctionBuild }}");
        changes.ShouldNotContain("azureSubscription");
        changes.ShouldNotContain("group:");
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-4/S4")]
    [Trait("AC", "FEAT-023/US-1/S1")]
    public void ImagesStage_KeepsThePublishImagesJob_AndGainsAnIndependentPackageFunctionJobWithoutAConnection()
    {
        var images = Stages()["Images"];

        // FEAT-020 part unchanged
        Regex.Count(images, "PublishContainer").ShouldBe(4);
        images.ShouldContain("azureSubscription: sc-aianimalfind-dev\n");
        Regex.Count(images, "azureSubscription").ShouldBe(1);
        images.ShouldContain("- job: PublishImages");

        // FEAT-023: the package job
        var package = images[images.IndexOf("- job: PackageFunction", StringComparison.Ordinal)..];
        package.ShouldNotContain("azureSubscription");
        package.ShouldNotContain("AcrName");
        package.ShouldContain("dotnet restore AIAnimalFind.slnx --locked-mode");
        package.ShouldContain("dotnet publish src/Services/AiAnalysis/AiAnalysis.Functions/AiAnalysis.Functions.csproj -c Release --no-restore -o $(Build.BinariesDirectory)/function");
        package.ShouldContain("pwsh: ./tools/cd/New-FunctionPackage.ps1");
        package.ShouldContain("artifact: function-package");
        package.ShouldContain("publish: $(Build.BinariesDirectory)/function-out");
        package.ShouldNotContain("condition:"); // published on every main run, so redeployFunctionBuild works for any of them

        // neither job is a prerequisite of the other
        images[images.IndexOf("    jobs:", StringComparison.Ordinal)..].ShouldNotContain("dependsOn");
        images.Replace("tools/cd/New-FunctionPackage.ps1", string.Empty, StringComparison.Ordinal).ShouldNotContain("tools/cd");
    }
}
