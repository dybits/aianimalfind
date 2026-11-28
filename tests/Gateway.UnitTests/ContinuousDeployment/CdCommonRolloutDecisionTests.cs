using System.Text.Json;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>Rollout decisions of tools/cd/CdCommon.ps1: tag ordering guard, revision verdict, fingerprint, record (through pwsh).</summary>
public sealed class CdCommonRolloutDecisionTests
{
    private const string Target = "acr.azurecr.io/aianimalfind/auth:12";

    [Fact]
    [Trait("AC", "FEAT-020/US-7/S1")]
    public void CompareImageTag_IsNumeric_AndRedeployBypassesTheNewerGuard()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var cases = new (string Live, string Target, string Mode, string Expected)[]
        {
            ("10", "12", "Rollout", "Update"),
            ("12", "12", "Rollout", "AlreadyOnTag"),
            ("14", "12", "Rollout", "SkippedNewerLive"),
            ("14", "12", "Redeploy", "Update"),
            ("9", "10", "Rollout", "Update"),
            ("10", "9", "Rollout", "SkippedNewerLive"),
        };
        var r = PwshRunner.RunCases("Compare-ImageTag -Live $c.live -Target $c.target -Mode $c.mode",
            cases.Select(c => (object)new { live = c.Live, target = c.Target, mode = c.Mode }));

        for (var i = 0; i < cases.Length; i++)
        {
            r[i].GetProperty("value").GetString().ShouldBe(cases[i].Expected, $"{cases[i].Live}/{cases[i].Target}/{cases[i].Mode}");
        }
    }

    private static object App(string latest = "auth--r2", string ready = "auth--r2", string image = "x:1", string env = "A", bool external = false, int minReplicas = 0, string suffix = "")
        => new
        {
            identity = new { type = "SystemAssigned" },
            properties = new
            {
                latestRevisionName = latest,
                latestReadyRevisionName = ready,
                configuration = new { ingress = new { external, targetPort = 8080 }, registries = new[] { new { server = "acr.azurecr.io", identity = "system" } }, secrets = new[] { new { name = "s", value = "SHOULD-NOT-MATTER" } } },
                template = new
                {
                    revisionSuffix = suffix,
                    containers = new[] { new { image, name = "app", env = new[] { new { name = "E", value = env } } } },
                    scale = new { minReplicas, maxReplicas = 1 },
                },
            },
        };

    private static object Revision(string name = "auth--r2", string prov = "Provisioned", string running = "Running", string health = "Healthy", string image = Target)
        => new { name, properties = new { provisioningState = prov, runningState = running, healthState = health, template = new { containers = new[] { new { image } } } } };

    [Fact]
    [Trait("AC", "FEAT-020/US-2/S1")]
    public void GetRevisionVerdict_CaseTable()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var cases = new (string Name, object App, object Revision, int? Alive, bool RequireAlive, string Previous, string Expected)[]
        {
            ("healthy", App(), Revision(), null, false, "auth--r1", "Healthy"),
            ("provisioning", App(), Revision(prov: "Provisioning", running: "Processing", health: "None"), null, false, "auth--r1", "Pending"),
            ("old still ready", App(ready: "auth--r1"), Revision(), null, false, "auth--r1", "Pending"),
            ("provisioning failed", App(), Revision(prov: "ProvisioningFailed"), null, false, "auth--r1", "Failed"),
            ("activation failed", App(), Revision(running: "ActivationFailed"), null, false, "auth--r1", "Failed"),
            ("degraded", App(), Revision(running: "Degraded"), null, false, "auth--r1", "Failed"),
            ("failed running", App(), Revision(running: "Failed"), null, false, "auth--r1", "Failed"),
            ("running", App(), Revision(running: "Running", health: "None"), null, false, "auth--r1", "Healthy"),
            ("scaled to zero provisioned", App(), Revision(running: "ScaledToZero", health: "None"), null, false, "auth--r1", "Healthy"),
            ("scaled to zero provisioning", App(), Revision(prov: "Provisioning", running: "ScaledToZero", health: "None"), null, false, "auth--r1", "Pending"),
            ("wrong image", App(), Revision(image: "acr.azurecr.io/aianimalfind/auth:11"), null, false, "auth--r1", "Failed"),
            ("revision not created", App(), Revision(name: "auth--r1"), null, false, "auth--r1", "Pending"),
            ("gateway 503", App(), Revision(), 503, true, "auth--r1", "Pending"),
            ("gateway 200", App(), Revision(), 200, true, "auth--r1", "Healthy"),
            ("web alive missing", App(), Revision(), null, true, "auth--r1", "Pending"),
            ("auth ignores alive", App(), Revision(), 503, false, "auth--r1", "Healthy"),
        };
        var fingerprintApp = App();
        var input = cases.Select(c => (object)new { app = c.App, revision = c.Revision, alive = c.Alive, requireAlive = c.RequireAlive, previous = c.Previous, name = c.Name });
        var script = "$fp = Get-ConfigFingerprint -AppJson $c.app; "
            + "$p = @{ App = $c.app; Revision = $c.revision; TargetImage = '" + Target + "'; Fingerprint = $fp; PreviousRevision = $c.previous }; "
            + "if ($null -ne $c.alive) { $p.Alive = [int]$c.alive }; if ($c.requireAlive) { $p.RequireAlive = $true }; Get-RevisionVerdict @p";
        var r = PwshRunner.RunCases(script, input);

        for (var i = 0; i < cases.Length; i++)
        {
            r[i].GetProperty("ok").GetBoolean().ShouldBeTrue(cases[i].Name);
            var value = r[i].GetProperty("value");
            value.GetProperty("Verdict").GetString().ShouldBe(cases[i].Expected, cases[i].Name);
            value.GetProperty("Reason").GetString().ShouldNotBeNullOrWhiteSpace(cases[i].Name);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-2/S2")]
    public void GetRevisionVerdict_FailsWhenTheFingerprintChanged()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var cases = new object[] { new { before = App(env: "A"), after = App(env: "B") } };
        var r = PwshRunner.RunCases(
            "$fp = Get-ConfigFingerprint -AppJson $c.before; Get-RevisionVerdict -App $c.after -Revision (ConvertFrom-Json '{\"name\":\"auth--r2\",\"properties\":{\"provisioningState\":\"Provisioned\",\"runningState\":\"Running\",\"healthState\":\"Healthy\",\"template\":{\"containers\":[{\"image\":\"" + Target + "\"}]}}}') -TargetImage '" + Target + "' -Fingerprint $fp",
            cases);

        r[0].GetProperty("value").GetProperty("Verdict").GetString().ShouldBe("Failed");
        r[0].GetProperty("value").GetProperty("Reason").GetString()!.ShouldContain("configuration changed");
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-2/S2")]
    public void GetRevisionVerdict_FailsWhenTheIngressTurnedExternalOrTheImageLeavesTheRegistry()
    {
        // SEC-020-04: the fingerprint covers the ingress and the target image is always one of our registry images, so both are caught during the rollout.
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var script = "$fp = Get-ConfigFingerprint -AppJson $c.before; "
            + "Get-RevisionVerdict -App $c.after -Revision $c.revision -TargetImage $c.target -Fingerprint $fp";
        var cases = new object[]
        {
            new { before = App(external: false), after = App(external: true), revision = Revision(), target = Target },
            new { before = App(), after = App(), revision = Revision(image: "docker.io/evil/auth:12"), target = Target },
        };
        var r = PwshRunner.RunCases(script, cases);

        r[0].GetProperty("value").GetProperty("Verdict").GetString().ShouldBe("Failed");
        r[1].GetProperty("value").GetProperty("Verdict").GetString().ShouldBe("Failed");
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-2/S2")]
    public void GetConfigFingerprint_IgnoresImageAndSuffix_ButSeesConfigurationChanges_AndIsHexOnly()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var cases = new object[]
        {
            App(),
            App(image: "other:2", suffix: "abc"),
            App(env: "B"),
            App(external: true),
            App(minReplicas: 1),
        };
        var r = PwshRunner.RunCases("Get-ConfigFingerprint -AppJson $c", cases);
        var f = r.Select(x => x.GetProperty("value").GetString()!).ToList();

        f[0].ShouldMatch("^[0-9a-f]{64}$");
        f[1].ShouldBe(f[0]);
        f.Skip(2).ShouldAllBe(x => x != f[0]);
        f.Skip(2).Distinct().Count().ShouldBe(3);
        f.ShouldAllBe(x => !x.Contains("SHOULD-NOT-MATTER", StringComparison.Ordinal));

        // property order never matters
        var shuffled = PwshRunner.RunCases(
            "$a = '{\"identity\":{\"type\":\"SystemAssigned\"},\"properties\":{\"template\":{\"scale\":{\"maxReplicas\":1}}}}'; $b = '{\"properties\":{\"template\":{\"scale\":{\"maxReplicas\":1}}},\"identity\":{\"type\":\"SystemAssigned\"}}'; "
            + "@((Get-ConfigFingerprint -AppJson $a), (Get-ConfigFingerprint -AppJson $b))",
            [new { }]);
        var pair = shuffled[0].GetProperty("value").EnumerateArray().Select(e => e.GetString()).ToList();
        pair[0].ShouldBe(pair[1]);
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-6/S1")]
    public void DeployRecord_IsBuiltFromNamedFieldsOnly_AndTheSummaryHoldsNoSecret()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var context = new
        {
            runId = "42",
            buildNumber = "42",
            commit = "abc123",
            prId = "14",
            requestedFor = "Some User",
            mode = "Rollout",
            startedAt = "2026-11-26T10:00:00Z",
            finishedAt = "2026-11-26T10:12:00Z",
            token = "eyJhbGciOiJIUzI1NiJ9.fake.token",
            note = "Password=hunter2",
        };
        var apps = new object[]
        {
            new { name = "ca-aianimalfind-auth-dev-sdc2", previousImage = "acr.azurecr.io/aianimalfind/auth:11", targetImage = "acr.azurecr.io/aianimalfind/auth:12", previousRevision = "auth--r1", newRevision = "auth--r2", provisioningState = "Provisioned", runningState = "Running", healthState = "Healthy", result = "Updated", secret = "eyJabc.def.ghi", connection = "Password=abc" },
        };
        var bad = new object[] { new { name = "x", result = "Weird" } };
        var script = "$rec = New-DeployRecord -Context $c.context -Apps @($c.apps) -Infra $c.infra; "
            + "@{ json = ($rec | ConvertTo-Json -Depth 8 -Compress); summary = (ConvertTo-DeploySummary -Record $rec) }";
        var r = PwshRunner.RunCases(script,
        [
            new { context, apps, infra = new { infraRequest = "INFRA-013", whatIfSummary = "2 create", deploymentName = "aaf-INFRA-013-42" } },
            new { context, apps = bad, infra = (object?)null },
        ]);

        var value = r[0].GetProperty("value");
        var json = value.GetProperty("json").GetString()!;
        var summary = value.GetProperty("summary").GetString()!;
        foreach (var text in new[] { json, summary })
        {
            text.ShouldNotContain("eyJ");
            text.ShouldNotContain("Password");
            text.ShouldNotContain("hunter2");
        }

        json.ShouldContain("\"prId\":\"14\"");
        json.ShouldContain("INFRA-013");
        json.ShouldContain("\"result\":\"Updated\"");
        summary.ShouldContain("| ca-aianimalfind-auth-dev-sdc2 | 11 | 12 | auth--r2 | Updated |");
        r[1].GetProperty("ok").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-6/S1")]
    public void NewDeployRecord_AcceptsHashtablesAsDeployContainerAppsBuildsThem()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        // Deploy-ContainerApps.ps1 builds context and apps as @{...} hashtables; the first real run (M3, 20261128.2) failed with
        // "result '' is not allowed" because Get-CdProperty only read PSObject properties.
        var script = "$ctx = @{ runId = '32'; buildNumber = '20261128.2'; mode = 'Rollout' }; "
            + "$apps = @(@{ name = 'ca-aianimalfind-auth-dev-sdc2'; previousImage = 'acr.azurecr.io/aianimalfind/auth:17'; targetImage = 'acr.azurecr.io/aianimalfind/auth:17'; result = 'AlreadyOnTag' }); "
            + "$rec = New-DeployRecord -Context $ctx -Apps $apps; "
            + "@{ json = ($rec | ConvertTo-Json -Depth 8 -Compress); nested = (Get-CdProperty -Object @{ a = @{ b = 'x' } } -Path @('a', 'b')) }";
        var r = PwshRunner.RunCases(script, [new { }]);

        var value = r[0].GetProperty("value");
        var json = value.GetProperty("json").GetString()!;
        json.ShouldContain("\"result\":\"AlreadyOnTag\"");
        json.ShouldContain("\"runId\":\"32\"");
        json.ShouldContain("\"name\":\"ca-aianimalfind-auth-dev-sdc2\"");
        value.GetProperty("nested").GetString().ShouldBe("x");
    }
}
