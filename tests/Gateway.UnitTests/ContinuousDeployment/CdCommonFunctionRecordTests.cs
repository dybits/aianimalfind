namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>Record and summary of the function deploy (FEAT-023 T5): named fields only, nothing sensitive in either.</summary>
public sealed class CdCommonFunctionRecordTests
{
    private static readonly object _context = new { runId = "501", buildNumber = "20261129.1", commit = "abcdef0123", prId = "21; rm -rf", requestedFor = "Dev Eloper" };

    private static object Function(string result, string skipReason = "", string? extra = null) => new
    {
        mode = "Deploy",
        previousDeploymentId = "0124b8ea-aaaa",
        previousBuildId = "manual-baseline",
        previousMd5 = "1B2M2Y8AsgTpgAmY7PhCfg==",
        targetBuildId = "501",
        targetCommit = "abcdef0123",
        targetSha256 = new string('a', 64),
        deploymentId = "0124b8ea-bbbb",
        writeStarted = true,
        start = "2026-11-29T10:00:00Z",
        end = "2026-11-29T10:05:00Z",
        checks = new { deploy = "Passed", host = "Passed", functions = "Passed", version = "Passed", eventGrid = "Passed" },
        result,
        skipReason,
        token = extra ?? "must not be copied",
    };

    [Theory]
    [InlineData("Deployed")]
    [InlineData("AlreadyOnBuild")]
    [InlineData("SkippedNewerLive")]
    [InlineData("Skipped")]
    [InlineData("RolledBack")]
    [InlineData("RollbackFailed")]
    [InlineData("Failed")]
    [InlineData("NotStarted")]
    [Trait("AC", "FEAT-023/US-6/S1")]
    public void Record_AcceptsEveryAllowedResult_CopiesOnlyNamedFields_AndSummarisesIt(string result)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases("$rec = New-FunctionRecord -Context $c.ctx -Function $c.fn; @{ rec = $rec; summary = (ConvertTo-FunctionSummary -Record $rec) }",
            [new { ctx = _context, fn = Function(result, result == "Skipped" ? "no function change" : string.Empty) }]);

        var value = r[0].GetProperty("value");
        var json = value.GetProperty("rec").GetRawText();
        json.ShouldNotContain("must not be copied");
        json.ShouldNotContain("token");
        value.GetProperty("rec").GetProperty("function").GetProperty("result").GetString().ShouldBe(result);
        value.GetProperty("rec").GetProperty("prId").GetString().ShouldBe("21"); // digits only
        var summary = value.GetProperty("summary").GetString()!;
        summary.ShouldContain("Commit abcdef0123");
        summary.ShouldContain("requested by Dev Eloper");
        if (result == "Skipped")
        {
            summary.ShouldContain("Function deploy skipped: no function change");
        }
        else
        {
            summary.ShouldContain("Build before: manual-baseline, build after: 501");
            summary.ShouldContain($"result: {result}");
            foreach (var check in new[] { "deploy", "host", "functions", "version", "eventGrid" })
            {
                summary.ShouldContain($"| {check} | Passed |");
            }
        }
    }

    [Theory]
    [InlineData("Updated")]
    [InlineData("deployed")]
    [InlineData("")]
    [InlineData("Deployed; rm")]
    [Trait("AC", "FEAT-023/US-6/S1")]
    public void Record_RejectsAResultThatIsNotAllowed(string result)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases("New-FunctionRecord -Context $c.ctx -Function $c.fn", [new { ctx = _context, fn = Function(result) }]);

        r[0].GetProperty("ok").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-023/NFR-7")]
    public void RecordAndSummary_NeverHoldATokenAUrlQueryOrALoggingCommand()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        const string hostile = "denied ##vso[task.complete result=Failed;] https://x.scm.azurewebsites.net/api/publish?sig=SECRETSIG&sv=1 Bearer eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJ4In0.abcDEF password=hunter2";
        var r = PwshRunner.RunCases("$rec = New-FunctionRecord -Context $c.ctx -Function $c.fn; @{ json = ($rec | ConvertTo-Json -Depth 6); summary = (ConvertTo-FunctionSummary -Record $rec) }",
            [new { ctx = new { runId = "1", buildNumber = hostile, commit = hostile, prId = "1", requestedFor = hostile }, fn = Function("Failed", hostile) }]);

        var value = r[0].GetProperty("value");
        foreach (var text in new[] { value.GetProperty("json").GetString()!, value.GetProperty("summary").GetString()! })
        {
            text.ShouldNotContain("##vso");
            text.ShouldNotContain("SECRETSIG");
            text.ShouldNotContain("sig=");
            text.ShouldNotContain("eyJ");
            text.ShouldNotContain("hunter2");
            text.ShouldNotContain("?sig");
        }
    }
}
