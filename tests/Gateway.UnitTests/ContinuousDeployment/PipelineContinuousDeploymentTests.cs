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

    private static readonly string[] _cdStages = ["Changes", "InfraPlan", "InfraApply", "Deploy"];

    [Fact]
    [Trait("AC", "FEAT-020/US-1/S7")]
    public void Switch_IsCommittedOff_AndEveryCdStageIsCompiledInOnlyWhenItIsOn()
    {
        // The flip PR changes this expectation to 'true' (and only this).
        Regex.IsMatch(Yaml, @"(?m)^  ContinuousDeployment: 'false'$").ShouldBeTrue();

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
            var plan = block.Contains("azureSubscription: sc-aianimalfind-dev-plan", StringComparison.Ordinal);
            var infra = block.Contains("azureSubscription: sc-aianimalfind-dev-infra", StringComparison.Ordinal);
            var rollout = Regex.IsMatch(block, @"azureSubscription: sc-aianimalfind-dev\s*$", RegexOptions.Multiline);
            plan.ShouldBe(name == "InfraPlan", $"{name}: plan connection");
            infra.ShouldBe(name == "InfraApply", $"{name}: infra connection");
            rollout.ShouldBe(name is "Images" or "Deploy", $"{name}: rollout connection");
        }

        Regex.Count(Yaml, @"azureSubscription: sc-aianimalfind-dev-plan").ShouldBe(1);
        Regex.Count(Yaml, @"azureSubscription: sc-aianimalfind-dev-infra").ShouldBe(1);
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
        Regex.IsMatch(stages["Deploy"], @"- deployment: Rollout[\s\S]*?timeoutInMinutes: 35[\s\S]*?environment: aianimalfind-dev").ShouldBeTrue();
        Regex.IsMatch(stages["InfraPlan"], @"- job: Plan[\s\S]*?timeoutInMinutes: 15").ShouldBeTrue();
        Regex.IsMatch(stages["Deploy"], @"- job: Rollback[\s\S]*?timeoutInMinutes: 20").ShouldBeTrue();
        Regex.Count(Yaml, @"environment: aianimalfind-dev").ShouldBe(2);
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
    [Trait("AC", "FEAT-020/US-1/S4")]
    public void Deploy_WaitsForTheInfraApply_AndRunsOnAppChangesOrARedeployTag()
    {
        var deploy = Stages()["Deploy"];
        var conditions = Regex.Matches(deploy[..deploy.IndexOf("      jobs:", StringComparison.Ordinal)], @"(?m)^\s*condition: (.*)$").Select(m => m.Groups[1].Value).ToList();
        conditions.Count.ShouldBe(2); // compile-time choice: with and without a redeployTag
        var condition = conditions[1];

        // redeployTag is never pasted into a runtime expression (a quote in the value could alter it)
        conditions.ShouldAllBe(c => !c.Contains("parameters.", StringComparison.Ordinal));
        deploy.ShouldContain("${{ if ne(parameters.redeployTag, '') }}:");
        conditions.ShouldAllBe(c => c.Contains("in(dependencies.InfraPlan.result", StringComparison.Ordinal));

        condition.ShouldContain("appChanged");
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
        Regex.IsMatch(yaml, @"- name: forceInfra\s*\n\s*type: boolean\s*\n\s*default: false").ShouldBeTrue();

        // No inline script text may contain a parameter or a variable macro: values come from env: only.
        foreach (Match script in Regex.Matches(string.Join("\n", _cdStages.Select(n => Stages()[n])), @"(?<ind>[ ]+)inlineScript: \|\n((?:\k<ind>[ ]{2}.*\n|\n)+)"))
        {
            script.Groups[1].Value.ShouldNotContain("${{");
            script.Groups[1].Value.ShouldNotContain("$(");
        }

        Regex.IsMatch(yaml, @"(?m)^\s*(REDEPLOY_TAG|FORCE_INFRA|TARGET_TAG): \$\{\{ parameters\.").ShouldBeTrue();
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
        changes.ShouldNotContain("azureSubscription");
        changes.ShouldNotContain("group:");
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-4/S4")]
    public void ImagesStage_IsUnchangedByContinuousDeployment()
    {
        var images = Stages()["Images"];

        Regex.Count(images, "PublishContainer").ShouldBe(4);
        images.ShouldContain("azureSubscription: sc-aianimalfind-dev\n");
        images.ShouldNotContain("tools/cd");
    }
}
