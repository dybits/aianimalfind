using System.Text.Json;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>What-if summary, sensitive changes and plan comparison of tools/cd/CdCommon.ps1 (through pwsh).</summary>
public sealed class CdCommonWhatIfTests
{
    private static string WhatIf(params (string Id, string Type)[] changes) =>
        JsonSerializer.Serialize(new { status = "Succeeded", changes = changes.Select(c => new { resourceId = c.Id, changeType = c.Type }) });

    private const string Sub = "/subscriptions/s/resourceGroups/rg/providers/";

    [Fact]
    [Trait("AC", "FEAT-020/US-5/S1")]
    public void GetWhatIfSummary_CountsEveryChangeType_AndListsDeletes()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var full = WhatIf(
            (Sub + "a/1", "Create"), (Sub + "a/2", "Create"), (Sub + "a/3", "Modify"), (Sub + "a/4", "Delete"),
            (Sub + "a/5", "NoChange"), (Sub + "a/6", "NoChange"), (Sub + "a/7", "NoChange"), (Sub + "a/8", "Ignore"));
        var r = PwshRunner.RunCases("$s = Get-WhatIfSummary -Json $c; @{ create = $s.Create; modify = $s.Modify; delete = $s.Delete; nochange = $s.NoChange; ignore = $s.Ignore; deletes = @($s.Deletes) }",
            [full, "{\"status\":\"Succeeded\",\"changes\":[]}", "{\"status\":\"Succeeded\"}", "not json"]);

        var v = r[0].GetProperty("value");
        (v.GetProperty("create").GetInt32(), v.GetProperty("modify").GetInt32(), v.GetProperty("delete").GetInt32(), v.GetProperty("nochange").GetInt32(), v.GetProperty("ignore").GetInt32())
            .ShouldBe((2, 1, 1, 3, 1));
        v.GetProperty("deletes").EnumerateArray().Select(e => e.GetString()).ShouldBe([Sub + "a/4"]);
        r[1].GetProperty("value").GetProperty("create").GetInt32().ShouldBe(0);
        r[2].GetProperty("value").GetProperty("delete").GetInt32().ShouldBe(0);
        r[3].GetProperty("ok").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-5/S6")]
    public void CompareWhatIfPlan_ComparesResourceAndChangeTypeOnly()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var plan = WhatIf((Sub + "a/1", "Create"), (Sub + "a/2", "Modify"), (Sub + "a/3", "NoChange"));
        var cases = new object[]
        {
            new { plan, current = WhatIf((Sub + "a/2", "Modify"), (Sub + "a/1", "Create")) },
            new { plan, current = WhatIf((Sub + "a/1", "Create"), (Sub + "a/2", "Modify"), (Sub + "a/9", "Create")) },
            new { plan, current = WhatIf((Sub + "a/1", "Create"), (Sub + "a/2", "Create")) },
            new { plan, current = WhatIf((Sub + "A/1", "Create"), (Sub + "a/2", "Modify")) },
            new { plan, current = WhatIf((Sub + "a/1", "Create"), (Sub + "a/2", "Modify"), (Sub + "a/3", "Ignore"), (Sub + "a/4", "NoChange")) },
            new { plan, current = "{ broken" },
        };
        var r = PwshRunner.RunCases("$x = Compare-WhatIfPlan -Plan $c.plan -Current $c.current; @{ equal = $x.Equal; diff = @($x.Differences) }", cases);

        r[0].GetProperty("value").GetProperty("equal").GetBoolean().ShouldBeTrue();
        r[1].GetProperty("value").GetProperty("equal").GetBoolean().ShouldBeFalse();
        r[1].GetProperty("value").GetProperty("diff")[0].GetString()!.ShouldContain("a/9");
        r[2].GetProperty("value").GetProperty("equal").GetBoolean().ShouldBeFalse();
        r[3].GetProperty("value").GetProperty("equal").GetBoolean().ShouldBeTrue();
        r[4].GetProperty("value").GetProperty("equal").GetBoolean().ShouldBeTrue();
        r[5].GetProperty("ok").GetBoolean().ShouldBeFalse(); // malformed JSON is never "equal"
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-5/S3")]
    public void GetWhatIfSensitiveChanges_ReturnsOnlyRealChangesOfCredentialsRolesAssignmentsAndLocks()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var json = WhatIf(
            (Sub + "Microsoft.Authorization/roleAssignments/x", "Create"),
            (Sub + "Microsoft.ManagedIdentity/userAssignedIdentities/i/federatedIdentityCredentials/c", "Modify"),
            (Sub + "Microsoft.ManagedIdentity/userAssignedIdentities/i/providers/Microsoft.Authorization/locks/l", "Delete"),
            ("/subscriptions/s/providers/Microsoft.Authorization/roleDefinitions/r", "Delete"),
            (Sub + "Microsoft.App/containerApps/a", "Modify"),
            (Sub + "Microsoft.Authorization/roleAssignments/y", "NoChange"),
            (Sub + "Microsoft.Authorization/ROLEASSIGNMENTS/z", "Ignore"),
            (Sub + "Microsoft.Authorization/RoleAssignments/m", "Create"));
        var r = PwshRunner.RunCases("@{ ids = @((Get-WhatIfSensitiveChanges -Json $c) | ForEach-Object ResourceId) }", [json]);

        var ids = r[0].GetProperty("value").GetProperty("ids").EnumerateArray().Select(e => e.GetString()!).ToList();
        ids.Count.ShouldBe(5);
        ids.ShouldNotContain(x => x.Contains("containerApps", StringComparison.Ordinal));
        ids.ShouldNotContain(x => x.EndsWith("/y", StringComparison.Ordinal) || x.EndsWith("/z", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-5/S3")]
    public void GetWhatIfSensitiveChanges_AlsoFlagsAttachedPipelineIdentities_AndCreatedIdentitiesAndDeploymentScripts()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        const string pipelineIdentity = "/subscriptions/s/resourceGroups/rg/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-aianimalfind-pipeline-infra-dev-sdc3";
        var json = JsonSerializer.Serialize(new
        {
            changes = new object[]
            {
                new { resourceId = Sub + "Microsoft.Web/sites/new", changeType = "Create", after = new { identity = new { userAssignedIdentities = new Dictionary<string, object> { [pipelineIdentity] = new { } } } } },
                new { resourceId = Sub + "Microsoft.App/containerApps/a", changeType = "Modify", after = new { identity = new { userAssignedIdentities = new Dictionary<string, object> { [pipelineIdentity.ToUpperInvariant()] = new { } } } } },
                new { resourceId = Sub + "Microsoft.ManagedIdentity/userAssignedIdentities/other", changeType = "Create", after = new { } },
                new { resourceId = Sub + "Microsoft.Resources/deploymentScripts/s", changeType = "Create", after = new { } },
                new { resourceId = Sub + "Microsoft.Web/sites/harmless", changeType = "Create", after = new { name = "x" } },
                new { resourceId = Sub + "Microsoft.Web/sites/nochange", changeType = "NoChange", after = new { identity = pipelineIdentity } },
                new { resourceId = Sub + "Microsoft.ManagedIdentity/userAssignedIdentities/x", changeType = "Modify", after = new { } },
            },
        });
        var r = PwshRunner.RunCases("@{ ids = @((Get-WhatIfSensitiveChanges -Json $c) | ForEach-Object ResourceId) }", [json]);

        var ids = r[0].GetProperty("value").GetProperty("ids").EnumerateArray().Select(e => e.GetString()!).ToList();
        ids.Count.ShouldBe(4);
        ids.ShouldContain(x => x.EndsWith("sites/new", StringComparison.Ordinal));
        ids.ShouldContain(x => x.EndsWith("containerApps/a", StringComparison.Ordinal));
        ids.ShouldContain(x => x.EndsWith("userAssignedIdentities/other", StringComparison.Ordinal));
        ids.ShouldContain(x => x.EndsWith("deploymentScripts/s", StringComparison.Ordinal));
    }
}
