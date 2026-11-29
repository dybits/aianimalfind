using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>
/// The function deploy scripts (FEAT-023 T8, T9, T12): dry runs through pwsh (no az, no network) and text pins of what they may and may not do.
/// All branch logic lives in CdCommon.ps1 and is covered by the verdict tests.
/// </summary>
public sealed class FunctionScriptStructureTests
{
    private static readonly string[] _functionScripts = ["Deploy-FunctionApp.ps1", "Test-EventGridSubscription.ps1", "New-FunctionPackage.ps1"];

    private static string Script(string name)
    {
        var text = Regex.Replace(RepositoryFiles.Read("tools/cd/" + name), @"<#.*?#>", string.Empty, RegexOptions.Singleline);
        return string.Join('\n', text.Split('\n').Where(l => !l.TrimStart().StartsWith('#')));
    }

    private static (int ExitCode, string Stdout, string Stderr) DryRunDeploy(string mode, string build, string suffix = "dev-sdc2", string resourceGroup = "rg-test")
    {
        var script = $"$env:MODE='{mode}'; $env:TARGET_BUILD_ID=$env:CD_TEST_INPUT; $env:RESOURCE_GROUP='{resourceGroup}'; $env:NAME_SUFFIX='{suffix}'; "
            + "& ./tools/cd/Deploy-FunctionApp.ps1 -DryRun; exit $LASTEXITCODE";
        return PwshRunner.Run(script, build);
    }

    [Theory]
    [InlineData("Deploy")]
    [InlineData("Redeploy")]
    [Trait("AC", "FEAT-023/US-1/S1")]
    public void DryRun_PrintsTheOrderedPlan_WithoutCallingAz(string mode)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var result = DryRunDeploy(mode, "123");

        result.ExitCode.ShouldBe(0, result.Stderr);
        var steps = new[] { "plan: preflight", "plan: capture previous", "plan: decide", "plan: record before upload", "plan: publish", "plan: verify", "plan: rollback on failure" };
        var positions = steps.Select(s => result.Stdout.IndexOf(s, StringComparison.Ordinal)).ToList();
        positions.ShouldAllBe(p => p >= 0);
        positions.ShouldBe(positions.Order().ToList());
        result.Stdout.ShouldContain("site=func-aianimalfind-dev-sdc2");
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-4/S1")]
    public void DryRun_RollbackAndVerifyOnly_PrintTheirOwnPlan()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var rollback = DryRunDeploy("Rollback", string.Empty);
        rollback.ExitCode.ShouldBe(0, rollback.Stderr);
        rollback.Stdout.ShouldContain("plan: publish function-previous.zip");
        rollback.Stdout.ShouldContain("plan: read function-record.json");
        rollback.Stdout.ShouldNotContain("plan: capture previous");

        var verify = DryRunDeploy("VerifyOnly", "123");
        verify.ExitCode.ShouldBe(0, verify.Stderr);
        verify.Stdout.ShouldContain("plan: verify");
        verify.Stdout.ShouldNotContain("plan: publish");
    }

    [Theory]
    [InlineData("Deploy", "abc", "dev-sdc2")]
    [InlineData("Deploy", "1;rm", "dev-sdc2")]
    [InlineData("Deploy", "$(x)", "dev-sdc2")]
    [InlineData("Deploy", "", "dev-sdc2")]
    [InlineData("Deploy", "12345678901", "dev-sdc2")]
    [InlineData("Redeploy", "abc", "dev-sdc2")]
    [InlineData("VerifyOnly", "", "dev-sdc2")]
    [InlineData("Destroy", "12", "dev-sdc2")]
    [InlineData("deploy", "12", "dev-sdc2")]
    [InlineData("Deploy", "12", "Dev;x")]
    [Trait("AC", "FEAT-023/US-7/S1")]
    public void DryRun_RejectsInvalidInput_WithExitCode2(string mode, string build, string suffix)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var result = DryRunDeploy(mode, build, suffix);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldNotContain("plan:");
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-7/S1")]
    public void DryRun_RejectsABadResourceGroup()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        DryRunDeploy("Deploy", "12", resourceGroup: "rg;x").ExitCode.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-5/S1")]
    public void EventGridDryRun_PrintsThePlan_AndRejectsBadInput()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var ok = PwshRunner.Run("$env:RESOURCE_GROUP='rg-test'; $env:NAME_SUFFIX='dev-sdc2'; & ./tools/cd/Test-EventGridSubscription.ps1 -DryRun; exit $LASTEXITCODE");
        ok.ExitCode.ShouldBe(0, ok.Stderr);
        ok.Stdout.ShouldContain("evgs-aianimalfind-listingstate-dev-sdc2");
        ok.Stdout.ShouldContain("GET only");

        var bad = PwshRunner.Run("$env:RESOURCE_GROUP='rg-test'; $env:NAME_SUFFIX='Dev;x'; & ./tools/cd/Test-EventGridSubscription.ps1 -DryRun; exit $LASTEXITCODE");
        bad.ExitCode.ShouldBe(2);
    }

    [Theory]
    [InlineData(true, true, "RolledBack", "RolledBack", "Succeeded", "RolledBack", false)]
    [InlineData(true, true, "RollbackFailed", "RolledBack", "Succeeded", "ROLLBACK FAILED", true)]
    [InlineData(true, true, "RolledBack", "RollbackFailed", "Succeeded", "ROLLBACK INCOMPLETE", true)]
    [InlineData(true, true, "RolledBack", "RolledBack", "Failed", "ROLLBACK INCOMPLETE", true)]
    [InlineData(true, true, "$(fnRollback.result)", "RolledBack", "Succeeded", "ROLLBACK FAILED", true)] // an unresolved macro = did not report
    [InlineData(false, true, "", "RolledBack", "", "RolledBack", false)]
    [InlineData(false, false, "", "", "", "NothingToRollBack", false)]
    [Trait("AC", "FEAT-023/US-4/S2")]
    public void RollbackOutcome_MapsTheRawStepResults(bool functionWritten, bool appsWritten, string functionStep, string appsStep, string eventGridStep, string outcome, bool red)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases(
            "Get-RollbackOutcome -FunctionWriteStarted ([bool]$c.fw) -AppsWritten ([bool]$c.aw) -FunctionStep $c.f -AppsStep $c.a -EventGridStep $c.e",
            [new { fw = functionWritten, aw = appsWritten, f = functionStep, a = appsStep, e = eventGridStep }]);

        var value = r[0].GetProperty("value");
        value.GetProperty("Outcome").GetString().ShouldBe(outcome);
        value.GetProperty("Red").GetBoolean().ShouldBe(red);
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-6/S2")]
    public void FunctionScripts_NeverReadSecretsOrCallForbiddenEndpoints()
    {
        foreach (var name in _functionScripts.Append("AzCli.ps1").Append("Write-RollbackOutcome.ps1"))
        {
            var text = Script(name);
            foreach (var forbidden in new[] { "listkeys", "config/list", "getFullUrl", "include-full-endpoint-url", "restart", "Compress-Archive", "Invoke-Expression", "az storage", "publishingcredentials", "listsecrets" })
            {
                text.ShouldNotContain(forbidden, Case.Insensitive, $"{name}: {forbidden}");
            }

            Regex.IsMatch(text, @"--method\s+(?!get\b)\w+", RegexOptions.IgnoreCase).ShouldBeFalse($"{name}: only GET may be sent through az rest");
            Regex.IsMatch(text, @"(?i)\bInvoke-(RestMethod|WebRequest)\b").ShouldBe(name == "AzCli.ps1", $"{name}: only AzCli.ps1 talks to the network");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-6/S2")]
    public void TheAuthorizationHeader_IsBuiltOnlyInAzCli_AndEveryBearerRequestChecksTheAllowList()
    {
        foreach (var name in _functionScripts.Append("Write-RollbackOutcome.ps1").Append("Deploy-ContainerApps.ps1"))
        {
            Regex.IsMatch(Script(name), @"(?i)Authorization\s*=|Bearer\s+\$|-Headers").ShouldBeFalse($"{name} must not build a header");
        }

        var wrapper = Script("AzCli.ps1");
        Regex.Count(wrapper, @"Authorization = ""Bearer \$Token""").ShouldBe(1);
        var request = wrapper[wrapper.IndexOf("function Invoke-BearerRequest", StringComparison.Ordinal)..];
        request.IndexOf("Test-AllowedHost", StringComparison.Ordinal).ShouldBeGreaterThan(0);
        request.IndexOf("Test-AllowedHost", StringComparison.Ordinal).ShouldBeLessThan(request.IndexOf("Invoke-WebRequest", StringComparison.Ordinal));
        wrapper.ShouldContain("task.setsecret");
        wrapper.ShouldContain("'rest', '--method', 'get'");
        Regex.Count(wrapper, "--method").ShouldBe(1);
        // the token is registered as a secret before it is returned, and never written with Write-Output
        wrapper.IndexOf("task.setsecret", StringComparison.Ordinal).ShouldBeLessThan(wrapper.IndexOf("return $token", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-3/S1")]
    public void DeployFunctionApp_WritesTheRecordBeforeTheUpload_UsesOneDeployWithoutRemoteBuild_AndFailsRedBeforeAnyWriteOnAMissingRole()
    {
        var text = Script("Deploy-FunctionApp.ps1");

        text.ShouldContain("api/publish?RemoteBuild=false&Deployer=aianimalfind-cd");
        text.ShouldContain("deploy role missing (INFRA-016)");
        text.ShouldContain("no previous package, manual restore needed");
        text.ShouldContain("Get-AzAccessToken");
        var started = text.IndexOf("$state.writeStarted = $true\n$state.result = 'Failed'", StringComparison.Ordinal);
        var recordFirst = text.IndexOf("Write-JsonFile 'function-record.json'", started, StringComparison.Ordinal);
        var upload = text.IndexOf("Send-Package $zipPath", StringComparison.Ordinal);
        started.ShouldBeGreaterThan(0);
        recordFirst.ShouldBeGreaterThan(started);
        upload.ShouldBeGreaterThan(recordFirst);

        // the previous package is captured before the decision and before the record
        text.IndexOf("function-previous.zip", StringComparison.Ordinal).ShouldBeGreaterThan(0);
        text.IndexOf("Get-FunctionDeployVerdict", StringComparison.Ordinal).ShouldBeGreaterThan(text.IndexOf("Read-MarkerFromZip $previousZip", StringComparison.Ordinal));

        // the record and the step outputs are written in finally, the record is built from named fields
        var finallyAt = text.IndexOf("} finally {", StringComparison.Ordinal);
        text.IndexOf("Write-FunctionRecords", finallyAt, StringComparison.Ordinal).ShouldBeGreaterThan(finallyAt);
        text.ShouldContain("New-FunctionRecord");
        text.ShouldContain("Set-StepOutput 'executed'");
        text.ShouldContain("Set-StepOutput 'result'");

        // exit codes: 2 before any write, 1 after
        text.ShouldContain("exit $script:ExitValidation");
        text.ShouldContain("exit $exitCode");
        text.ShouldContain("redeployFunctionBuild");
        text.ShouldContain("restore the last manual zip by hand");

        // only the pipeline-governed reads happen through the allow-listed wrappers
        text.ShouldNotContain("Invoke-AzJson");
        Regex.IsMatch(text, @"(?m)^\s*(&\s*)?az\s").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-5/S3")]
    public void EventGridCheck_ReadsOnly_AndNeverAsksForTheKeyRevealingUrl()
    {
        var text = Script("Test-EventGridSubscription.ps1");

        text.ShouldContain("Test-EventGridVerdict");
        text.ShouldContain("Invoke-AzRest");
        text.ShouldContain("eventSubscriptions/$($names.EventSubscription)");
        text.ShouldNotContain("getFullUrl", Case.Insensitive);
        text.ShouldNotContain("include-full-endpoint-url", Case.Insensitive);
        text.ShouldNotContain("--method", Case.Insensitive);
        Regex.IsMatch(text, @"(?i)\b(PUT|PATCH|DELETE|POST)\b").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-4/S1")]
    public void ContainerAppsRollback_ReportsItsResult_ForTheOutcomeStep()
    {
        var text = Script("Deploy-ContainerApps.ps1");

        text.ShouldContain("variable=result;isOutput=true");
        text.ShouldContain("appsWritten");
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [Trait("AC", "FEAT-023/US-4/S3")]
    public void Rollback_ExitsWithoutAnyAzureRead_WhenNoFunctionWriteWasStarted(bool recordExists, bool writeStarted)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var dir = Path.Combine(Path.GetTempPath(), "aaf-rb-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            if (recordExists)
            {
                File.WriteAllText(Path.Combine(dir, "function-record.json"), $"{{\"function\":{{\"writeStarted\":{(writeStarted ? "true" : "false")}}}}}");
            }

            // az is shadowed by a function that fails the test if it is ever called
            var script = $"function az {{ Write-Output 'AZ-WAS-CALLED'; $global:LASTEXITCODE = 1 }}; $env:MODE='Rollback'; $env:RESOURCE_GROUP='rg-test'; $env:NAME_SUFFIX='dev-sdc2'; "
                + $"$env:PREVIOUS_FILE='{Path.Combine(dir, "function-previous.json")}'; & ./tools/cd/Deploy-FunctionApp.ps1; exit $LASTEXITCODE";
            var result = PwshRunner.Run(script);

            result.ExitCode.ShouldBe(0, result.Stdout + result.Stderr);
            result.Stdout.ShouldNotContain("AZ-WAS-CALLED");
            result.Stdout.ShouldContain("nothing to roll back");
            result.Stdout.ShouldContain("variable=result;isOutput=true]NothingToRollBack");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-4/S3")]
    public void DeployFunctionApp_DecidesAboutTheRollbackBeforeThePreflightReads()
    {
        var text = Script("Deploy-FunctionApp.ps1");

        var decision = text.IndexOf("$wrote = ", StringComparison.Ordinal);
        decision.ShouldBeGreaterThan(0);
        decision.ShouldBeLessThan(text.IndexOf("Get-AzSubscriptionId", StringComparison.Ordinal));
        decision.ShouldBeLessThan(text.IndexOf("Get-AzAccessToken", StringComparison.Ordinal));
        Regex.Count(text, @"\$wrote = ").ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-3/S1")]
    public void DeployFunctionApp_DoesNotPollADeploymentStatus_BecauseNoSuchRoleActionExists()
    {
        var text = Script("Deploy-FunctionApp.ps1");

        text.ShouldNotContain("deploymentStatus", Case.Insensitive);
        text.ShouldNotContain("-DeploymentStatus");
        text.ShouldContain("Get-Arm '/host/default/properties/status'");
        text.ShouldContain("Get-Arm '/functions'");
    }
}
