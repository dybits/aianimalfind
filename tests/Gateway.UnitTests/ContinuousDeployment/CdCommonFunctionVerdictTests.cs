namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>Verdicts of the function deploy (FEAT-023 T4): deploy decision, verify, Event Grid check and the joint rollback plan. Pure functions through pwsh.</summary>
public sealed class CdCommonFunctionVerdictTests
{
    private const string Md5A = "1B2M2Y8AsgTpgAmY7PhCfg==";
    private const string Md5B = "ICy5YqxZB1uWSwcVLSNLcA==";

    // ---------------- deploy verdict ----------------

    [Theory]
    [InlineData("100", "101", "Deploy", "Deploy")]
    [InlineData("101", "101", "Deploy", "AlreadyOnBuild")]
    [InlineData("101", "101", "Redeploy", "AlreadyOnBuild")]
    [InlineData("102", "101", "Deploy", "SkippedNewerLive")]
    [InlineData("102", "101", "Redeploy", "Deploy")]
    [InlineData("9", "10", "Deploy", "Deploy")] // integer, not string, comparison
    [InlineData("manual-baseline", "101", "Deploy", "Deploy")]
    [InlineData("", "101", "Deploy", "Deploy")]
    [InlineData("manual-baseline", "101", "Redeploy", "Deploy")]
    [Trait("AC", "FEAT-023/US-9/S1")]
    public void DeployVerdict_DecidesPerActiveAndTargetBuild(string active, string target, string mode, string expected)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases("Get-FunctionDeployVerdict -ActiveBuildId $c.a -TargetBuildId $c.t -Mode $c.m", [new { a = active, t = target, m = mode }]);

        r[0].GetProperty("value").GetString().ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-9/S1")]
    public void DeployVerdict_RejectsAnInvalidTargetBuild()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases("Get-FunctionDeployVerdict -ActiveBuildId '1' -TargetBuildId $c", ["abc", "1;x", "", "12345678901"]);

        r.ShouldAllBe(x => !x.GetProperty("ok").GetBoolean());
    }

    // ---------------- verify verdict ----------------

    private sealed record VerifyCase
    {
        public string Name { get; init; } = "healthy";

        public object Kudu { get; init; } = new { ActiveDeploymentId = "D2", Status = "Success" };

        public string Previous { get; init; } = "D1";

        public string Deployment { get; init; } = "D2";

        public string? Arm { get; init; } = "RuntimeSuccessful";

        public object? Host { get; init; } = new { State = "Running", Errors = Array.Empty<string>() };

        public object[] Functions { get; init; } =
        [
            new { Name = "ListingStateTrigger", IsDisabled = false },
            new { Name = "DailyMaintenance", IsDisabled = false },
        ];

        public string ExpectedMd5 { get; init; } = Md5A;

        public string ActiveMd5 { get; init; } = Md5A;

        public string ExpectedBuild { get; init; } = string.Empty;

        public string ActiveBuild { get; init; } = string.Empty;

        public string Verdict { get; init; } = "Healthy";

        public string ReasonContains { get; init; } = string.Empty;
    }

    private static readonly VerifyCase[] _verifyCases =
    [
        new(),
        new() { Name = "healthy without deploymentStatus", Arm = null },
        new() { Name = "healthy with unknown deployment id", Deployment = string.Empty, Kudu = new { ActiveDeploymentId = "D2", Status = "Success" } },
        new() { Name = "healthy by build id marker", ExpectedMd5 = string.Empty, ActiveMd5 = string.Empty, ExpectedBuild = "456", ActiveBuild = "456" },
        new() { Name = "kudu field missing is tolerated", Kudu = new { ActiveDeploymentId = "D2" } },

        new() { Name = "still the old deployment", Verdict = "Pending", Kudu = new { ActiveDeploymentId = "D1", Status = "Success" }, Deployment = string.Empty, ReasonContains = "has not changed" },
        new() { Name = "active is another deployment", Verdict = "Pending", Kudu = new { ActiveDeploymentId = "D9", Status = "Success" }, ReasonContains = "not the active one" },
        new() { Name = "no active deployment", Verdict = "Pending", Kudu = new { ActiveDeploymentId = string.Empty, Status = string.Empty }, ReasonContains = "no active deployment" },
        new() { Name = "kudu says in progress", Verdict = "Pending", Kudu = new { ActiveDeploymentId = "D2", Status = "InProgress" }, ReasonContains = "InProgress" },
        new() { Name = "arm still running", Verdict = "Pending", Arm = "RuntimeInProgress", ReasonContains = "RuntimeInProgress" },
        new() { Name = "arm build failed fails fast", Verdict = "Failed", Arm = "BuildFailed", Kudu = new { ActiveDeploymentId = "D1", Status = "Success" }, ReasonContains = "BuildFailed" },
        new() { Name = "arm runtime failed", Verdict = "Failed", Arm = "RuntimeFailed", ReasonContains = "RuntimeFailed" },
        new() { Name = "kudu says failed", Verdict = "Failed", Kudu = new { ActiveDeploymentId = "D2", Status = "Failed" }, ReasonContains = "Failed" },

        new() { Name = "host starting", Verdict = "Pending", Host = new { State = "Starting", Errors = Array.Empty<string>() }, ReasonContains = "host not running" },
        new() { Name = "host stopped", Verdict = "Pending", Host = new { State = "Stopped", Errors = Array.Empty<string>() }, ReasonContains = "host not running" },
        new() { Name = "host unreadable", Verdict = "Pending", Host = null, ReasonContains = "host not running" },
        new() { Name = "host in error state", Verdict = "Failed", Host = new { State = "Error", Errors = Array.Empty<string>() }, ReasonContains = "host not running" },
        new() { Name = "host reports errors", Verdict = "Failed", Host = new { State = "Running", Errors = new[] { "Error indexing method 'X'" } }, ReasonContains = "1 error" },

        new() { Name = "function missing", Verdict = "Pending", Functions = [new { Name = "DailyMaintenance", IsDisabled = false }], ReasonContains = "function missing: ListingStateTrigger" },
        new() { Name = "no function listed", Verdict = "Pending", Functions = [], ReasonContains = "function missing: ListingStateTrigger, DailyMaintenance" },
        new() { Name = "function disabled", Verdict = "Failed", Functions = [new { Name = "ListingStateTrigger", IsDisabled = false }, new { Name = "DailyMaintenance", IsDisabled = true }], ReasonContains = "function disabled: DailyMaintenance" },

        new() { Name = "wrong package hash", Verdict = "Failed", ActiveMd5 = Md5B, ReasonContains = "deployed version mismatch" },
        new() { Name = "wrong build marker", Verdict = "Failed", ExpectedMd5 = string.Empty, ActiveMd5 = string.Empty, ExpectedBuild = "456", ActiveBuild = "455", ReasonContains = "deployed version mismatch" },
        new() { Name = "md5 equal needs no marker", ExpectedBuild = "456", ActiveBuild = string.Empty },
        new() { Name = "md5 differs but marker matches", ActiveMd5 = Md5B, ExpectedBuild = "456", ActiveBuild = "456" },
        new() { Name = "md5 differs and marker names another build", Verdict = "Failed", ActiveMd5 = Md5B, ExpectedBuild = "456", ActiveBuild = "455", ReasonContains = "deployed version mismatch" },
        new() { Name = "md5 differs and marker is missing", Verdict = "Failed", ActiveMd5 = Md5B, ExpectedBuild = "456", ActiveBuild = "manual-baseline", ReasonContains = "no build marker" },
        new() { Name = "md5 differs and marker not read", Verdict = "Failed", ActiveMd5 = Md5B, ExpectedBuild = "456", ActiveBuild = string.Empty, ReasonContains = "cannot be read" },
        new() { Name = "no md5 and marker matches", ActiveMd5 = string.Empty, ExpectedBuild = "456", ActiveBuild = "456" },
        new() { Name = "version unreadable", Verdict = "Failed", ExpectedMd5 = string.Empty, ActiveMd5 = string.Empty, ReasonContains = "cannot be read" },
        new() { Name = "md5 expected but not read falls back to marker", ActiveMd5 = string.Empty, ExpectedBuild = "456", ActiveBuild = "456" },
    ];

    [Fact]
    [Trait("AC", "FEAT-023/US-3/S1")]
    [Trait("AC", "FEAT-023/US-3/S2")]
    [Trait("AC", "FEAT-023/US-3/S3")]
    public void VerifyVerdict_CoversEveryHealthyPendingAndFailedBranch()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var cases = _verifyCases.Select(c => (object)new
        {
            kudu = c.Kudu,
            prev = c.Previous,
            dep = c.Deployment,
            arm = c.Arm,
            host = c.Host,
            fns = c.Functions,
            em = c.ExpectedMd5,
            am = c.ActiveMd5,
            eb = c.ExpectedBuild,
            ab = c.ActiveBuild,
        });
        var r = PwshRunner.RunCases(
            "Get-FunctionVerifyVerdict -Kudu $c.kudu -PreviousDeploymentId $c.prev -DeploymentId $c.dep -DeploymentStatus $c.arm -HostStatus $c.host -Functions @($c.fns) "
            + "-ExpectedMd5 $c.em -ActiveMd5 $c.am -ExpectedBuildId $c.eb -ActiveBuildId $c.ab",
            cases);

        r.Count.ShouldBe(_verifyCases.Length);
        for (var i = 0; i < _verifyCases.Length; i++)
        {
            var expected = _verifyCases[i];
            r[i].GetProperty("ok").GetBoolean().ShouldBeTrue($"{expected.Name}: {r[i]}");
            var value = r[i].GetProperty("value");
            value.GetProperty("Verdict").GetString().ShouldBe(expected.Verdict, $"{expected.Name}: {value}");
            value.GetProperty("Reason").GetString()!.ShouldContain(expected.ReasonContains, Case.Insensitive, expected.Name);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-3/S1")]
    public void VerifyVerdict_ReportsEachCheck_AndNeverEchoesATokenFromAStatusText()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases(
            "$h = @{ State = 'Running'; Errors = @() }; $f = @(@{ Name = 'ListingStateTrigger'; IsDisabled = $false }, @{ Name = 'DailyMaintenance'; IsDisabled = $false }); "
            + "$ok = Get-FunctionVerifyVerdict -Kudu @{ ActiveDeploymentId = 'D2'; Status = 'Success' } -PreviousDeploymentId 'D1' -DeploymentId 'D2' -HostStatus $h -Functions $f -ExpectedMd5 $c.m -ActiveMd5 $c.m; "
            + "$bad = Get-FunctionVerifyVerdict -Kudu @{ ActiveDeploymentId = 'D2'; Status = 'Failed ##vso[task.complete result=Succeeded;] sig=abc123 Bearer eyJhbGciOi.eyJzdWIiOi.abc' } -DeploymentId 'D2'; "
            + "@{ ok = $ok; bad = $bad }",
            [new { m = Md5A }]);

        var value = r[0].GetProperty("value");
        var checks = value.GetProperty("ok").GetProperty("Checks");
        foreach (var name in new[] { "deploy", "host", "functions", "version" })
        {
            checks.GetProperty(name).GetString().ShouldBe("Passed", name);
        }

        var reason = value.GetProperty("bad").GetProperty("Reason").GetString()!;
        reason.ShouldNotContain("##vso");
        reason.ShouldNotContain("abc123");
        reason.ShouldNotContain("eyJ");
    }

    // ---------------- Event Grid ----------------

    private const string Host = "func-aianimalfind-dev-sdc2.azurewebsites.net";

    private static object Subscription(string provisioning = "Succeeded", string endpointType = "WebHook", string? baseUrl = null, string prefix = "/blobServices/default/containers/listing-state/blobs/") => new
    {
        properties = new
        {
            provisioningState = provisioning,
            destination = new { endpointType, properties = new { endpointBaseUrl = baseUrl ?? $"https://{Host}/runtime/webhooks/blobs" } },
            filter = new { subjectBeginsWith = prefix },
        },
    };

    [Theory]
    [InlineData("ok", true, "Succeeded")]
    [InlineData("awaiting", false, "AwaitingManualAction")]
    [InlineData("failed", false, "provisioningState")]
    [InlineData("endpoint type", false, "expected WebHook")]
    [InlineData("other host", false, "base URL")]
    [InlineData("other path", false, "base URL")]
    [InlineData("other container", false, "listing-state")]
    [InlineData("query is ignored", true, "Succeeded")]
    [InlineData("missing", false, "does not exist")]
    [Trait("AC", "FEAT-023/US-5/S1")]
    [Trait("AC", "FEAT-023/US-5/S2")]
    public void EventGridVerdict_AcceptsOnlyASucceededWebhookToThisFunctionAndContainer(string scenario, bool ok, string reasonContains)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        object? subscription = scenario switch
        {
            "ok" or "missing" => scenario == "ok" ? Subscription() : null,
            "awaiting" => Subscription("AwaitingManualAction"),
            "failed" => Subscription("Failed"),
            "endpoint type" => Subscription(endpointType: "EventHub"),
            "other host" => Subscription(baseUrl: "https://evil.azurewebsites.net/runtime/webhooks/blobs"),
            "other path" => Subscription(baseUrl: $"https://{Host}/api/other"),
            "other container" => Subscription(prefix: "/blobServices/default/containers/photos/blobs/"),
            _ => Subscription(baseUrl: $"https://{Host}/runtime/webhooks/blobs?functionName=Host.Functions.X&code=SECRETKEY"),
        };

        var r = PwshRunner.RunCases($"Test-EventGridVerdict -Subscription $c.s -DefaultHostName '{Host}'", [new { s = subscription }]);

        var value = r[0].GetProperty("value");
        value.GetProperty("Ok").GetBoolean().ShouldBe(ok, scenario);
        var reason = value.GetProperty("Reason").GetString()!;
        reason.ShouldContain(reasonContains, Case.Insensitive, scenario);
        reason.ShouldNotContain("SECRETKEY");
    }

    // ---------------- joint rollback plan (architecture 1.6) ----------------

    [Theory]
    // function written, apps written (Q2b): function first, then apps, then the Event Grid re-check
    [InlineData(true, true, "Succeeded", "Succeeded", "Succeeded", "RolledBack", "FunctionBack,AppsBack,EventGridRecheck", false)]
    // function rollback fails: apps still go back (Q2), run red ROLLBACK FAILED
    [InlineData(true, true, "Failed", "Succeeded", "NotRun", "ROLLBACK FAILED", "FunctionBack,AppsBack,EventGridRecheck", true)]
    [InlineData(true, true, "Failed", "Failed", "Failed", "ROLLBACK FAILED", "FunctionBack,AppsBack,EventGridRecheck", true)]
    // apps fail after the function was restored
    [InlineData(true, true, "Succeeded", "Failed", "Succeeded", "ROLLBACK INCOMPLETE", "FunctionBack,AppsBack,EventGridRecheck", true)]
    // Event Grid is not healthy after the restore
    [InlineData(true, true, "Succeeded", "Succeeded", "Failed", "ROLLBACK INCOMPLETE", "FunctionBack,AppsBack,EventGridRecheck", true)]
    // function-only release (no app step, e.g. redeployFunctionBuild): apps untouched
    [InlineData(true, false, "Succeeded", "NotRun", "Succeeded", "RolledBack", "FunctionBack,EventGridRecheck", false)]
    [InlineData(true, false, "Failed", "NotRun", "NotRun", "ROLLBACK FAILED", "FunctionBack,EventGridRecheck", true)]
    // apps failed, the function step never wrote: as FEAT-020
    [InlineData(false, true, "NotRun", "Succeeded", "NotRun", "RolledBack", "AppsBack", false)]
    [InlineData(false, true, "NotRun", "Failed", "NotRun", "ROLLBACK FAILED", "AppsBack", true)]
    // nothing was written at all
    [InlineData(false, false, "NotRun", "NotRun", "NotRun", "NothingToRollBack", "", false)]
    // a cancelled rollback counts as not done
    [InlineData(true, true, "NotRun", "NotRun", "NotRun", "ROLLBACK FAILED", "FunctionBack,AppsBack,EventGridRecheck", true)]
    [Trait("AC", "FEAT-023/US-4/S1")]
    [Trait("AC", "FEAT-023/US-4/S2")]
    [Trait("AC", "FEAT-023/US-2/S2")]
    public void RollbackPlan_PutsFunctionBackFirst_NeverSkipsTheApps_AndNamesTheOutcome(
        bool functionWritten, bool appsWritten, string function, string apps, string eventGrid, string outcome, string actions, bool red)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases(
            "Get-FunctionRollbackPlan -FunctionWriteStarted ([bool]$c.fw) -AppsWritten ([bool]$c.aw) -FunctionBack $c.f -AppsBack $c.a -EventGridRecheck $c.e",
            [new { fw = functionWritten, aw = appsWritten, f = function, a = apps, e = eventGrid }]);

        var value = r[0].GetProperty("value");
        value.GetProperty("Outcome").GetString().ShouldBe(outcome);
        value.GetProperty("Actions").EnumerateArray().Select(e => e.GetString()).ShouldBe(actions.Length == 0 ? [] : actions.Split(','));
        value.GetProperty("Red").GetBoolean().ShouldBe(red);
        if (red)
        {
            value.GetProperty("Label").GetString().ShouldBe($"{outcome} - manual action needed");
        }
    }
}
