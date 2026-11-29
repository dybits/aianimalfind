using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>The CD scripts: dry run through pwsh (no az), and text checks of what they may and may not do.</summary>
public sealed class CdScriptTests
{
    private static readonly string[] _scriptNames =
    [
        "AzCli.ps1", "CdCommon.ps1", "Compare-WhatIf.ps1", "Deploy-ContainerApps.ps1", "Get-ChangedAreas.ps1", "Get-LiveImageTag.ps1",
        "Deploy-FunctionApp.ps1", "New-FunctionPackage.ps1", "Test-EventGridSubscription.ps1", "Write-RollbackOutcome.ps1", "Invoke-Migrator.ps1",
    ];

    /// <summary>Script text without comments (comments may name what is forbidden).</summary>
    private static string Script(string name)
    {
        var text = Regex.Replace(RepositoryFiles.Read("tools/cd/" + name), @"<#.*?#>", string.Empty, RegexOptions.Singleline);
        return string.Join('\n', text.Split('\n').Where(l => !l.TrimStart().StartsWith('#')));
    }

    private static (int ExitCode, string Stdout, string Stderr) DryRun(string mode, string tag, string suffix = "dev-sdc2")
    {
        var script = $"$env:MODE='{mode}'; $env:TARGET_TAG=$env:CD_TEST_INPUT; $env:RESOURCE_GROUP='rg-test'; $env:ACR_NAME='craianimalfinddev'; $env:NAME_SUFFIX='{suffix}'; "
            + "& ./tools/cd/Deploy-ContainerApps.ps1 -DryRun; exit $LASTEXITCODE";
        return PwshRunner.Run(script, tag);
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-4/S2")]
    public void DryRun_PrintsTheOrderedPlan_ForAValidInput_WithoutCallingAz()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var result = DryRun("Rollout", "12");

        result.ExitCode.ShouldBe(0);
        var plan = result.Stdout;
        var tier1 = plan.IndexOf("tier 1 auth, main", StringComparison.Ordinal);
        var tier2 = plan.IndexOf("tier 2 gateway, web", StringComparison.Ordinal);
        var verify = plan.IndexOf("plan: verify", StringComparison.Ordinal);
        var rollback = plan.IndexOf("plan: rollback", StringComparison.Ordinal);
        tier1.ShouldBeGreaterThan(0);
        tier2.ShouldBeGreaterThan(tier1);
        verify.ShouldBeGreaterThan(tier2);
        rollback.ShouldBeGreaterThan(verify);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("1;rm")]
    [InlineData("")]
    [InlineData("12345678901")]
    [Trait("AC", "FEAT-020/US-7/S1")]
    public void DryRun_RejectsAnInvalidTargetTag_WithExitCode2(string tag)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var result = DryRun("Rollout", tag);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldNotContain("plan:");
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-7/S1")]
    public void DryRun_RejectsAnUnknownMode_AndABadNameSuffix()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        DryRun("Destroy", "12").ExitCode.ShouldBe(2);
        DryRun("Rollout", "12", "Dev;x").ExitCode.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-1/S3")]
    public void Scripts_DotSourceTheLibrary_AndNeverUseDynamicExecutionOrWriteHost()
    {
        foreach (var name in _scriptNames.Where(n => n != "CdCommon.ps1"))
        {
            var text = Script(name);
            Regex.IsMatch(text, @"\. \(Join-Path \$PSScriptRoot '(CdCommon|AzCli)\.ps1'\)").ShouldBeTrue(name);
        }

        foreach (var name in _scriptNames)
        {
            var text = Script(name);
            Regex.IsMatch(text, @"(?i)\bInvoke-Expression\b|\biex\b").ShouldBeFalse(name);
            text.ShouldNotContain("Write-Host", Case.Sensitive, name);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-4/S1")]
    public void Scripts_ContainNoDestructiveOrSecretReadingAzureCommand()
    {
        foreach (var name in _scriptNames)
        {
            var text = Script(name);
            Regex.IsMatch(text, @"(?i)az[^
]*delete").ShouldBeFalse(name);
            Regex.IsMatch(text, @"(?i)\baz\b[^\n]*\bdelete\b").ShouldBeFalse(name);
            foreach (var forbidden in new[] { "listSecrets", "list-secrets", "revision restart", "az role", "az keyvault", "az storage", "az sql", "secret list", "az ad ", "az group", "az deployment" })
            {
                text.ShouldNotContain(forbidden, Case.Insensitive, $"{name}: {forbidden}");
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-6/S3")]
    public void OnlyTheAzCliWrapperCallsAz_AndEveryScriptValueComesFromTheEnvironmentOrTypedParameters()
    {
        foreach (var name in _scriptNames.Where(n => n != "AzCli.ps1"))
        {
            Regex.IsMatch(Script(name), @"(?m)^\s*(&\s*)?az\s|&\s*az\b").ShouldBeFalse($"{name} must call az only through Invoke-AzJson");
        }

        var wrapper = Script("AzCli.ps1");
        Regex.Count(wrapper, @"&\s*az\s+@Arguments").ShouldBe(1);
        wrapper.ShouldContain("Test-AzErrorRetryable");
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-2/S3")]
    public void Deploy_UpdatesOnlyTheImage_NoWaitOnlyOnUpdate_AndWritesThePreviousStateFirst()
    {
        var text = Script("Deploy-ContainerApps.ps1");

        var update = Regex.Match(text, @"'containerapp', 'update'[^\r\n]*").Value;
        update.ShouldContain("'--image', $image, '--no-wait'");
        foreach (var other in new[] { "--set-env-vars", "--min-replicas", "--max-replicas", "--revision-suffix", "--cpu", "--memory", "--replace-env-vars", "--target-port", "--ingress" })
        {
            text.ShouldNotContain(other);
        }

        Regex.Count(text, @"--no-wait").ShouldBe(1);
        Regex.Count(text, @"'containerapp', 'update'").ShouldBe(1);
        var previous = text.IndexOf("Write-JsonFile 'deploy-previous.json'", StringComparison.Ordinal);
        var firstUpdate = text.IndexOf("Start-ImageUpdate $app $states[$app.Key].TargetImage", StringComparison.Ordinal);
        previous.ShouldBeGreaterThan(0);
        firstUpdate.ShouldBeGreaterThan(previous);
        // FEAT-023: the file written first says that apps were written (the joint rollback reads it)
        text.IndexOf("appsWritten = $true", previous, StringComparison.Ordinal).ShouldBeGreaterThan(previous);
        text.IndexOf("appsWritten = $true", previous, StringComparison.Ordinal).ShouldBeLessThan(firstUpdate);
        // the record survives an az error after the first update
        var tryAt = text.IndexOf("try {", text.IndexOf("Start-ImageUpdate $app", StringComparison.Ordinal) - 900, StringComparison.Ordinal);
        tryAt.ShouldBeGreaterThan(0);
        var finallyAt = text.IndexOf("} finally {", StringComparison.Ordinal);
        finallyAt.ShouldBeGreaterThan(tryAt);
        text.IndexOf("Write-DeployRecords $states $previous $startedAt $mode", finallyAt, StringComparison.Ordinal).ShouldBeGreaterThan(finallyAt);
        text.ShouldContain("ROLLBACK FAILED");
        text.ShouldContain("redeployTag");
        text.ShouldContain("exit $script:ExitValidation");
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-1/S4")]
    [Trait("AC", "FEAT-023/US-1/S3")]
    public void GetChangedAreas_ReadsOnlyTheEnvironment_AndSetsTheNineOutputs()
    {
        var text = Script("Get-ChangedAreas.ps1");

        foreach (var variable in new[] { "BUILD_REASON", "REDEPLOY_TAG", "REDEPLOY_FUNCTION_BUILD", "FORCE_INFRA" })
        {
            text.ShouldContain("$env:" + variable);
        }

        foreach (var output in new[] { "appChanged", "infraChanged", "infraRequest", "prId", "deployMode", "pipelineChanged", "functionChanged", "functionMode", "migrationDatabases" })
        {
            text.ShouldContain($"Set-StageOutput '{output}'");
        }

        text.ShouldContain("Deploy skipped: no application change");
        text.ShouldContain("Function deploy skipped: no function change");
    }
}
