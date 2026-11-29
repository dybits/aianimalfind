namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>
/// Run 51 (function deploy, check M1): Wait-Function printed its "verify:" lines with Write-Output, so its return value was an array
/// (lines + the verdict) and "$verdict.Verdict" failed. The same pattern made Wait-Apps (Deploy-ContainerApps.ps1) return a non-empty array
/// instead of $false, so a failed app rollout looked healthy. In PowerShell everything a function writes to the output stream is its value:
/// only the statement helpers below may use Write-Output; every other function logs with [Console]::Out.WriteLine (stdout, not the return value).
/// </summary>
public sealed class ScriptOutputPollutionTests
{
    [Fact]
    [Trait("AC", "FEAT-023/US-3/S1")]
    public void OnlyStatementHelpers_UseWriteOutput_InsideFunctions()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        const string script =
            "$found = foreach ($f in Get-ChildItem ./tools/cd/*.ps1) { "
            + "$ast = [System.Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref]$null, [ref]$null); "
            + "foreach ($fn in $ast.FindAll({ $args[0] -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $true)) { "
            + "if ($fn.Name -match '^(Stop-Validation|Set-StepOutput|Set-StageOutput|Write-[A-Za-z]+)$') { continue }; "
            + "foreach ($c in $fn.Body.FindAll({ $args[0] -is [System.Management.Automation.Language.CommandAst] -and $args[0].GetCommandName() -eq 'Write-Output' }, $true)) { "
            + "'{0}:{1}:{2}' -f $f.Name, $fn.Name, $c.Extent.StartLineNumber } } }; "
            + "ConvertTo-Json -Compress -InputObject @($found)";

        var r = PwshRunner.Run(script);

        r.ExitCode.ShouldBe(0, r.Stderr);
        r.Stdout.Trim().ShouldBe("[]", "Write-Output inside a function becomes its return value: " + r.Stdout);
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-3/S2")]
    public void WaitApps_ReturnsABoolean_WhenMeasureAppLogs()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        // Wait-Apps and Measure-App are lifted out of the script and run with a stubbed Measure step, so the return type is checked for real.
        const string script =
            "$ast = [System.Management.Automation.Language.Parser]::ParseFile((Resolve-Path ./tools/cd/Deploy-ContainerApps.ps1), [ref]$null, [ref]$null); "
            + "$wait = $ast.FindAll({ $args[0] -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $args[0].Name -eq 'Wait-Apps' }, $true)[0].Extent.Text; "
            + ". ([scriptblock]::Create($wait)); "
            + "$measure = $ast.FindAll({ $args[0] -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $args[0].Name -eq 'Measure-App' }, $true)[0].Extent.Text; "
            + "if ($measure -match 'Write-Output') { throw 'Measure-App writes to the output stream' }; "
            + "function Measure-App($app, $state) { [Console]::Out.WriteLine('auth: revision=x verdict=Failed'); $state.Verdict = 'Failed' }; "
            + "$script:TierTimeout = [TimeSpan]::FromSeconds(5); $script:PollSeconds = 0; "
            + "$states = @{ auth = @{ Verdict = 'Pending' } }; "
            + "$v = Wait-Apps @(@{ Key = 'auth' }) $states; "
            + "'RESULT=' + (ConvertTo-Json -Compress ([ordered]@{ type = $v.GetType().Name; value = $v }))";

        var r = PwshRunner.Run(script);

        r.ExitCode.ShouldBe(0, r.Stderr);
        r.Stdout.ShouldContain("auth: revision=x verdict=Failed");
        r.Stdout.ShouldContain("RESULT={\"type\":\"Boolean\",\"value\":false}");
    }
}
