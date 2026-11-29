using System.Text.Json;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>Change detection and input validation of tools/cd/CdCommon.ps1 (run through pwsh, one process per class).</summary>
public sealed class CdCommonChangeDetectionTests
{
    private sealed record AreaCase(string Name, string[] Files, string Reason, string RedeployTag, bool ForceInfra, bool App, bool Infra, string Mode, bool Function = false, string FunctionMode = "None", string RedeployFunctionBuild = "");

    private static readonly AreaCase[] _areaCases =
    [
        new("main api", ["src/Services/Main/Main.Api/Program.cs"], "IndividualCI", "", false, true, false, "Rollout"),
        new("packages props", ["Directory.Packages.props"], "IndividualCI", "", false, true, false, "Rollout", true, "Deploy"),
        new("build props", ["Directory.Build.props"], "IndividualCI", "", false, true, false, "Rollout", true, "Deploy"),
        new("global json", ["global.json"], "IndividualCI", "", false, true, false, "Rollout", true, "Deploy"),
        new("nuget config", ["NuGet.config"], "IndividualCI", "", false, true, false, "Rollout", true, "Deploy"),
        new("tests only", ["tests/Foo/BarTests.cs"], "IndividualCI", "", false, false, false, "None"),
        new("readme only", ["README.md"], "IndividualCI", "", false, false, false, "None"),
        new("pipeline yaml", ["azure-pipelines.yml"], "IndividualCI", "", false, false, false, "None"),
        new("tools", ["tools/cd/CdCommon.ps1"], "IndividualCI", "", false, false, false, "None"),
        new("docs", ["docs/features/x.md"], "IndividualCI", "", false, false, false, "None"),
        new("infra only", ["infra/main.bicep"], "IndividualCI", "", false, false, true, "None"),
        new("both", ["src/a.cs", "infra/b.bicep"], "IndividualCI", "", false, true, true, "Rollout"),
        new("empty", [], "IndividualCI", "", false, false, false, "None"),
        new("src as suffix", ["mysrc/x", "docs/src/x.md"], "IndividualCI", "", false, false, false, "None"),
        new("windows separators", ["src\\Gateway\\Program.cs", "infra\\main.bicep"], "IndividualCI", "", false, true, true, "Rollout"),
        new("pull request", ["src/a.cs", "infra/b.bicep"], "PullRequest", "", false, false, false, "None"),
        new("manual redeploy", [], "Manual", "123", false, true, false, "Redeploy"),
        new("manual without tag", ["src/a.cs"], "Manual", "", false, false, false, "None"),
        new("force infra", [], "Manual", "", true, false, true, "None"),

        // FEAT-023: the function is its own area
        new("aianalysis only", ["src/Services/AiAnalysis/AiAnalysis.Domain/X.cs"], "IndividualCI", "", false, false, false, "None", true, "Deploy"),
        new("contracts only", ["src/BuildingBlocks/Contracts/ListingStateV1.cs"], "IndividualCI", "", false, true, false, "Rollout", true, "Deploy"),
        new("email building block", ["src/BuildingBlocks/Email/X.cs"], "IndividualCI", "", false, true, false, "Rollout"),
        new("main and aianalysis", ["src/Services/Main/Main.Api/Program.cs", "src/Services/AiAnalysis/AiAnalysis.Functions/Program.cs"], "IndividualCI", "", false, true, false, "Rollout", true, "Deploy"),
        new("aianalysis windows separators", ["src\\Services\\AiAnalysis\\AiAnalysis.Functions\\Program.cs"], "IndividualCI", "", false, false, false, "None", true, "Deploy"),
        new("aianalysis lookalike", ["src/Services/AiAnalysisX/a.cs", "src/Services/aianalysis/a.cs"], "IndividualCI", "", false, true, false, "Rollout", false, "None"),
        new("tests of aianalysis", ["tests/AiAnalysis.UnitTests/A.cs"], "IndividualCI", "", false, false, false, "None"),
        new("infra and tools and docs are not function inputs", ["infra/main.bicep", "tools/cd/x.ps1", "docs/x.md", "azure-pipelines.yml"], "IndividualCI", "", false, false, true, "None"),
        new("manual function redeploy", [], "Manual", "", false, false, false, "None", true, "Redeploy", "77"),
        new("manual function redeploy ignores files", ["src/Services/Main/Main.Api/Program.cs"], "Manual", "", false, false, false, "None", true, "Redeploy", "77"),
        new("manual without function build", ["src/Services/AiAnalysis/AiAnalysis.Functions/Program.cs"], "Manual", "", false, false, false, "None"),
        new("manual both parameters", [], "Manual", "123", false, true, false, "Redeploy", true, "Redeploy", "77"),
        new("manual tag only leaves the function", [], "Manual", "123", false, true, false, "Redeploy"),
        new("pull request with function build", ["src/Services/AiAnalysis/A.cs"], "PullRequest", "", false, false, false, "None", false, "None", "77"),
    ];

    [Fact]
    [Trait("AC", "FEAT-020/US-1/S4")]
    [Trait("AC", "FEAT-023/US-1/S1")]
    public void GetChangedAreas_DecidesAppInfraAndFunction_PerCaseTable()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var cases = _areaCases.Select(c => (object)new { files = c.Files, reason = c.Reason, tag = c.RedeployTag, force = c.ForceInfra, build = c.RedeployFunctionBuild });
        var results = PwshRunner.RunCases("Get-ChangedAreas -Files @($c.files) -Reason $c.reason -RedeployTag $c.tag -ForceInfra:([bool]$c.force) -RedeployFunctionBuild $c.build", cases);

        results.Count.ShouldBe(_areaCases.Length);
        for (var i = 0; i < _areaCases.Length; i++)
        {
            var expected = _areaCases[i];
            results[i].GetProperty("ok").GetBoolean().ShouldBeTrue(expected.Name);
            var value = results[i].GetProperty("value");
            value.GetProperty("AppChanged").GetBoolean().ShouldBe(expected.App, expected.Name);
            value.GetProperty("InfraChanged").GetBoolean().ShouldBe(expected.Infra, expected.Name);
            value.GetProperty("Mode").GetString().ShouldBe(expected.Mode, expected.Name);
            value.GetProperty("FunctionChanged").GetBoolean().ShouldBe(expected.Function, expected.Name);
            value.GetProperty("FunctionMode").GetString().ShouldBe(expected.FunctionMode, expected.Name);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-1/S4")]
    public void GetChangedAreas_RejectsAnInvalidRedeployFunctionBuild()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var invalid = new[] { "abc", "12 34", "1;x", "$(x)", "12345678901" };
        var results = PwshRunner.RunCases("Get-ChangedAreas -Files @() -Reason 'Manual' -RedeployFunctionBuild $c", invalid);

        results.ShouldAllBe(r => !r.GetProperty("ok").GetBoolean());
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-2/S1")]
    public void NoAppProject_ReferencesAnAiAnalysisProject_SoTheAppExclusionStaysTrue()
    {
        var offenders = new List<string>();
        foreach (var area in new[] { "src/Services/Auth", "src/Services/Main", "src/Gateway", "src/Web" })
        {
            foreach (var project in RepositoryFiles.Files(area, "*.csproj"))
            {
                if (File.ReadAllText(project).Contains("AiAnalysis", StringComparison.OrdinalIgnoreCase))
                {
                    offenders.Add(project);
                }
            }
        }

        offenders.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-7/S1")]
    public void GetChangedAreas_RejectsAnInvalidRedeployTag()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var invalid = new[] { "abc", "12 34", "1;x", "$(x)", "12345678901" };
        var results = PwshRunner.RunCases("Get-ChangedAreas -Files @() -Reason 'Manual' -RedeployTag $c", invalid);

        results.ShouldAllBe(r => !r.GetProperty("ok").GetBoolean());
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-1/S5")]
    public void ImageReferenceAndLiveTag_AcceptOnlyRegistryImagesOnOneTag()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        const string acr = "craianimalfinddevsdc2";
        string Img(string repo, string tag) => $"{acr}.azurecr.io/aianimalfind/{repo}:{tag}";
        var references = new[]
        {
            (Img("auth", "12"), true),
            (Img("main", "12"), true),
            (Img("gateway", "1234567890"), true),
            (Img("web", "7"), true),
            ("mcr.microsoft.com/k8se/quickstart:latest", false),
            ("evil.azurecr.io/aianimalfind/auth:12", false),
            (Img("auth", "latest"), false),
            (Img("auth", "12a"), false),
            ($"{acr}.azurecr.io/aianimalfind/other:12", false),
        };
        var refResults = PwshRunner.RunCases($"(Test-ImageReference -Image $c -AcrName '{acr}').Valid", references.Select(r => (object)r.Item1));
        for (var i = 0; i < references.Length; i++)
        {
            refResults[i].GetProperty("value").GetBoolean().ShouldBe(references[i].Item2, references[i].Item1);
        }

        var sets = new object[]
        {
            new[] { Img("auth", "12"), Img("main", "12"), Img("gateway", "12"), Img("web", "12") },
            new[] { Img("auth", "12"), Img("main", "13"), Img("gateway", "12"), Img("web", "12") },
            new[] { Img("auth", "12"), Img("main", "12"), Img("gateway", "12"), "mcr.microsoft.com/k8se/quickstart:latest" },
            new[] { Img("auth", "12"), Img("main", "12"), Img("gateway", "12") },
        };
        var live = PwshRunner.RunCases($"Resolve-LiveTag -Images @($c) -AcrName '{acr}'", sets);
        live[0].GetProperty("value").GetString().ShouldBe("12");
        live[1].GetProperty("error").GetString()!.ShouldContain("mixed tags");
        live[2].GetProperty("error").GetString()!.ShouldContain("not bootstrapped");
        live[3].GetProperty("ok").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-5/S2")]
    public void GetInfraRequest_ValidatesTheMarker_AndFlagsAnUnchangedOne()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var cases = new object[]
        {
            new { text = "INFRA-013\n", files = new[] { "infra/change-request.txt" } },
            new { text = "INFRA-013\r\n", files = new[] { "infra\\change-request.txt" } },
            new { text = "INFRA-013\n", files = new[] { "infra/main.bicep" } },
            new { text = "INFRA-13\n", files = Array.Empty<string>() },
            new { text = "infra-013\n", files = Array.Empty<string>() },
            new { text = "INFRA-0133\n", files = Array.Empty<string>() },
            new { text = "INFRA-013\nINFRA-014\n", files = Array.Empty<string>() },
            new { text = "", files = Array.Empty<string>() },
        };
        var r = PwshRunner.RunCases("Get-InfraRequest -Text $c.text -ChangedFiles @($c.files)", cases);

        r[0].GetProperty("value").GetProperty("Id").GetString().ShouldBe("INFRA-013");
        r[0].GetProperty("value").GetProperty("Unchanged").GetBoolean().ShouldBeFalse();
        r[1].GetProperty("value").GetProperty("Id").GetString().ShouldBe("INFRA-013");
        r[1].GetProperty("value").GetProperty("Unchanged").GetBoolean().ShouldBeFalse();
        r[2].GetProperty("value").GetProperty("Unchanged").GetBoolean().ShouldBeTrue();
        r.Skip(3).ShouldAllBe(x => !x.GetProperty("ok").GetBoolean());
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-6/S3")]
    public void PullRequestId_VersionCheck_AndRetryRules()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var ids = PwshRunner.RunCases("Get-PullRequestId -Subject $c",
            ["Merged PR 14: Fix", "Merge pull request 14 from x into main", "no id here", "Merge pull request 1;rm -rf /"]);
        ids.Select(x => x.GetProperty("value").GetString()).ShouldBe(["14", "14", "", "1"]);

        var versions = PwshRunner.RunCases("Test-AzCliVersion -Version $c", ["2.76.0", "2.90.0", "2.75.9", "2.9.0", "garbage"]);
        versions.Select(x => x.GetProperty("ok").GetBoolean()).ShouldBe([true, true, false, false, false]);

        var retry = new[]
        {
            ("ERROR: 429 Too Many Requests", true),
            ("503 Service Unavailable", true),
            ("Bad Gateway", true),
            ("The operation timed out", true),
            ("Temporary failure in name resolution", true),
            ("403 AuthorizationFailed", false),
            ("401 Unauthorized", false),
            ("400 BadRequest", false),
            ("ResourceNotFound", false),
            ("InvalidTemplate", false),
        };
        var retryResults = PwshRunner.RunCases("Test-AzErrorRetryable -Text $c", retry.Select(x => (object)x.Item1));
        for (var i = 0; i < retry.Length; i++)
        {
            retryResults[i].GetProperty("value").GetBoolean().ShouldBe(retry[i].Item2, retry[i].Item1);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-1/S1")]
    public void GetCdNames_DerivesTheNames_AndRejectsABadSuffix_AndMatchesMainBicepTemplates()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases("$n = Get-CdNames -NameSuffix $c; @{ env = $n.Environment; gw = @($n.Apps | Where-Object Key -eq 'gateway')[0].Name; names = @($n.Apps | ForEach-Object Name) }",
            ["dev-sdc2", "Dev", "dev sdc", "dev;x"]);

        r[0].GetProperty("value").GetProperty("env").GetString().ShouldBe("cae-aianimalfind-dev-sdc2");
        r[0].GetProperty("value").GetProperty("gw").GetString().ShouldBe("ca-aianimalfind-gw-dev-sdc2");
        r[0].GetProperty("value").GetProperty("names").EnumerateArray().Select(e => e.GetString()).ShouldBe(
            ["ca-aianimalfind-auth-dev-sdc2", "ca-aianimalfind-main-dev-sdc2", "ca-aianimalfind-gw-dev-sdc2", "ca-aianimalfind-web-dev-sdc2"]);
        r.Skip(1).ShouldAllBe(x => !x.GetProperty("ok").GetBoolean());

        var bicep = RepositoryFiles.Read("infra/main.bicep");
        foreach (var template in new[] { "'ca-aianimalfind-auth-${env}-${suffix}'", "'ca-aianimalfind-main-${env}-${suffix}'", "'ca-aianimalfind-gw-${env}-${suffix}'", "'ca-aianimalfind-web-${env}-${suffix}'", "'cae-aianimalfind-${env}-${suffix}'" })
        {
            bicep.ShouldContain(template);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-5/S3")]
    public void GetChangedAreas_FlagsAChangedPipelineOrCdScript_ForTheApprover()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var cases = new (string[] Files, string Reason, bool Expected)[]
        {
            (["azure-pipelines.yml"], "IndividualCI", true),
            (["tools/cd/Compare-WhatIf.ps1"], "IndividualCI", true),
            (["tools\\cd\\CdCommon.ps1"], "IndividualCI", true),
            (["tools/ci/check-vulnerable-packages.ps1", "src/a.cs", "mytools/cd/x"], "IndividualCI", false),
            (["azure-pipelines.yml"], "PullRequest", false),
        };
        var r = PwshRunner.RunCases("(Get-ChangedAreas -Files @($c.files) -Reason $c.reason).PipelineChanged", cases.Select(c => (object)new { files = c.Files, reason = c.Reason }));

        for (var i = 0; i < cases.Length; i++)
        {
            r[i].GetProperty("value").GetBoolean().ShouldBe(cases[i].Expected, string.Join(",", cases[i].Files));
        }
    }
}
