using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>SEC-023-01: a function package is redeployed only from a successful main build of this pipeline. Pure verdict, URL builder, script and YAML pins.</summary>
public sealed class FunctionBuildProvenanceTests
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";

    private static object Build(
        string id = "500",
        string definition = "7",
        string branch = "refs/heads/main",
        string reason = "individualCI",
        string status = "completed",
        string result = "succeeded",
        string sourceVersion = Commit) => new { id = int.Parse(id, System.Globalization.CultureInfo.InvariantCulture), definition = new { id = int.Parse(definition, System.Globalization.CultureInfo.InvariantCulture) }, sourceBranch = branch, reason, status, result, sourceVersion };

    [Fact]
    [Trait("AC", "SEC-023-01")]
    public void Verdict_AcceptsOnlyAFinishedSuccessfulMainBuildOfThisPipeline_EachRuleFailingAlone()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var cases = new (string Name, object? Build, bool Ok, string Reason)[]
        {
            ("good CI build", Build(), true, "successful main build"),
            ("good manual build on main", Build(reason: "manual"), true, "successful main build"),
            ("uppercase commit is normalised", Build(sourceVersion: Commit.ToUpperInvariant()), true, "successful main build"),
            ("other pipeline", Build(definition: "8"), false, "another pipeline"),
            ("other branch", Build(branch: "refs/heads/feature/x"), false, "not run on main"),
            ("pull request branch", Build(branch: "refs/pull/12/merge", reason: "pullRequest"), false, "not run on main"),
            ("pull request on main branch name", Build(reason: "pullRequest"), false, "pull request"),
            ("not completed", Build(status: "inProgress"), false, "not completed"),
            ("failed", Build(result: "failed"), false, "did not succeed"),
            ("partially succeeded", Build(result: "partiallySucceeded"), false, "did not succeed"),
            ("canceled", Build(result: "canceled"), false, "did not succeed"),
            ("other run id", Build(id: "501"), false, "not the requested build"),
            ("no commit", Build(sourceVersion: ""), false, "no valid commit"),
            ("bad commit", Build(sourceVersion: "abc; rm -rf"), false, "no valid commit"),
            ("no document", null, false, "could not be read"),
        };

        var r = PwshRunner.RunCases("Get-FunctionBuildSourceVerdict -Build $c.b -DefinitionId '7' -BuildId '500'", cases.Select(c => (object)new { b = c.Build }));

        for (var i = 0; i < cases.Length; i++)
        {
            r[i].GetProperty("ok").GetBoolean().ShouldBeTrue(cases[i].Name);
            var value = r[i].GetProperty("value");
            value.GetProperty("Ok").GetBoolean().ShouldBe(cases[i].Ok, cases[i].Name);
            value.GetProperty("Reason").GetString()!.ShouldContain(cases[i].Reason, Case.Insensitive, cases[i].Name);
            value.GetProperty("SourceVersion").GetString().ShouldBe(cases[i].Ok ? Commit : string.Empty, cases[i].Name);
        }
    }

    [Fact]
    [Trait("AC", "SEC-023-01")]
    public void Verdict_NeverEchoesAValueFromTheDocument()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var hostile = Build(branch: "refs/heads/##vso[task.complete result=Succeeded;]SECRET", result: "Bearer eyJhbGciOiJ.eyJzdWIiOi.abc");
        var r = PwshRunner.RunCases("Get-FunctionBuildSourceVerdict -Build $c -DefinitionId '7' -BuildId '500'", [hostile]);

        var reason = r[0].GetProperty("value").GetProperty("Reason").GetString()!;
        reason.ShouldNotContain("##vso");
        reason.ShouldNotContain("SECRET");
        reason.ShouldNotContain("eyJ");
    }

    [Theory]
    [InlineData("https://dev.azure.com/myorg/", "9c1e6d54-0a9b-4b69-8c27-0b53a4a3a111", "500", true)]
    [InlineData("https://evil.example/myorg/", "9c1e6d54-0a9b-4b69-8c27-0b53a4a3a111", "500", false)]
    [InlineData("http://dev.azure.com/myorg/", "9c1e6d54-0a9b-4b69-8c27-0b53a4a3a111", "500", false)]
    [InlineData("https://dev.azure.com/myorg", "9c1e6d54-0a9b-4b69-8c27-0b53a4a3a111", "500", false)]
    [InlineData("https://dev.azure.com/my org/", "9c1e6d54-0a9b-4b69-8c27-0b53a4a3a111", "500", false)]
    [InlineData("https://dev.azure.com/myorg/../x/", "9c1e6d54-0a9b-4b69-8c27-0b53a4a3a111", "500", false)]
    [InlineData("https://dev.azure.com/myorg/", "not-a-guid", "500", false)]
    [InlineData("https://dev.azure.com/myorg/", "9c1e6d54-0a9b-4b69-8c27-0b53a4a3a111", "5/../0", false)]
    [InlineData("https://dev.azure.com/myorg/", "9c1e6d54-0a9b-4b69-8c27-0b53a4a3a111", "abc", false)]
    [Trait("AC", "SEC-023-01")]
    public void BuildUrl_IsExactlyTheBuildDocumentOfTheOrganisation(string collection, string project, string build, bool ok)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases("New-AdoBuildUrl -CollectionUri $c.a -ProjectId $c.p -BuildId $c.b", [new { a = collection, p = project, b = build }]);

        r[0].GetProperty("ok").GetBoolean().ShouldBe(ok);
        if (ok)
        {
            r[0].GetProperty("value").GetString().ShouldBe($"{collection}{project}/_apis/build/builds/{build}?api-version=7.1");
        }
    }

    [Theory]
    [InlineData(Commit, Commit, true)]
    [InlineData("0123456789ABCDEF0123456789ABCDEF01234567", Commit, true)]
    [InlineData("1123456789abcdef0123456789abcdef01234567", Commit, false)]
    [InlineData("abcdef0", "abcdef0", false)] // short ids are not accepted for the release gate
    [InlineData("", Commit, false)]
    [InlineData(Commit, "", false)]
    [Trait("AC", "SEC-023-01")]
    public void PackageCommit_MustEqualTheCommitOfTheVerifiedRun(string infoCommit, string source, bool expected)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases("Compare-PackageCommit -InfoCommit $c.i -SourceVersion $c.s", [new { i = infoCommit, s = source }]);

        r[0].GetProperty("value").GetBoolean().ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "SEC-023-01")]
    public void Script_DryRunsAfterValidatingInput_AndRefusesBadInputWithExitCode2()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        const string env = "$env:COLLECTION_URI='https://dev.azure.com/myorg/'; $env:PROJECT_ID='9c1e6d54-0a9b-4b69-8c27-0b53a4a3a111'; $env:DEFINITION_ID='7'; ";
        var ok = PwshRunner.Run(env + "$env:BUILD_ID='500'; & ./tools/cd/Test-FunctionBuildSource.ps1 -DryRun; exit $LASTEXITCODE");
        ok.ExitCode.ShouldBe(0, ok.Stderr);
        ok.Stdout.ShouldContain("plan: require the same pipeline definition");

        PwshRunner.Run(env + "$env:BUILD_ID='5x'; & ./tools/cd/Test-FunctionBuildSource.ps1 -DryRun; exit $LASTEXITCODE").ExitCode.ShouldBe(2);
        PwshRunner.Run(env + "$env:BUILD_ID='500'; $env:DEFINITION_ID='7;x'; & ./tools/cd/Test-FunctionBuildSource.ps1 -DryRun; exit $LASTEXITCODE").ExitCode.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "SEC-023-01")]
    public void Script_HasNoTokenOnACommandLine_AndCallsOnlyTheWrapper()
    {
        var text = string.Join('\n', RepositoryFiles.Read("tools/cd/Test-FunctionBuildSource.ps1").Split('\n').Where(l => !l.TrimStart().StartsWith('#')));

        text.ShouldContain("$env:SYSTEM_ACCESSTOKEN");
        text.ShouldContain("Get-AdoBuild");
        text.ShouldContain("Get-FunctionBuildSourceVerdict");
        Regex.IsMatch(text, @"(?i)Invoke-WebRequest|Invoke-RestMethod|Authorization|\baz\b\s").ShouldBeFalse();
        text.ShouldNotContain("Write-Host");
        // the wrapper registers the token as a secret before the call and builds the address only through the validated builder
        var wrapper = RepositoryFiles.Read("tools/cd/AzCli.ps1");
        var body = wrapper[wrapper.IndexOf("function Get-AdoBuild", StringComparison.Ordinal)..];
        body.IndexOf("task.setsecret", StringComparison.Ordinal).ShouldBeLessThan(body.IndexOf("Invoke-WebRequest", StringComparison.Ordinal));
        body.ShouldContain("New-AdoBuildUrl");
        body.ShouldContain("-Method GET");
    }

    [Fact]
    [Trait("AC", "SEC-023-01")]
    public void Yaml_ChecksTheProvenanceBeforeTheDownload_AndPassesTheTokenThroughEnvOnly()
    {
        var yaml = RepositoryFiles.Read("azure-pipelines.yml").Replace("\r\n", "\n", StringComparison.Ordinal);
        var rollout = Regex.Match(yaml, @"- deployment: Rollout[\s\S]*?- job: Rollback").Value;

        var check = rollout.IndexOf("pwsh: ./tools/cd/Test-FunctionBuildSource.ps1", StringComparison.Ordinal);
        var download = rollout.IndexOf("DownloadPipelineArtifact@2", StringComparison.Ordinal);
        var apps = rollout.IndexOf("scriptPath: tools/cd/Deploy-ContainerApps.ps1", StringComparison.Ordinal);
        check.ShouldBeGreaterThan(0);
        check.ShouldBeLessThan(download);
        check.ShouldBeLessThan(apps); // nothing is written before the source is verified
        rollout[..check].ShouldContain("- ${{ if ne(parameters.redeployFunctionBuild, '') }}:");

        var step = rollout[check..rollout.IndexOf("# FEAT-024 step 0", StringComparison.Ordinal)];
        step.ShouldContain("name: provenance");
        step.ShouldContain("SYSTEM_ACCESSTOKEN: $(System.AccessToken)");
        step.ShouldContain("DEFINITION_ID: $(System.DefinitionId)");
        step.ShouldContain("COLLECTION_URI: $(System.CollectionUri)");
        step.ShouldContain("PROJECT_ID: $(System.TeamProjectId)");
        step.ShouldContain("BUILD_ID: ${{ parameters.redeployFunctionBuild }}");
        step.ShouldNotContain("azureSubscription");

        // the token appears twice, in env: the provenance check and step 0 of FEAT-024 (MigratorPipelineTests pins that one); nowhere else, and never on a command line
        Regex.Count(yaml, @"System\.AccessToken").ShouldBe(2);
        rollout.ShouldContain("EXPECTED_COMMIT: $(provenance.sourceVersion)");
    }

    [Fact]
    [Trait("AC", "SEC-023-01")]
    public void DeployFunctionApp_ComparesThePackageCommitWithTheVerifiedCommit_BeforeAnyWrite()
    {
        var text = string.Join('\n', RepositoryFiles.Read("tools/cd/Deploy-FunctionApp.ps1").Split('\n').Where(l => !l.TrimStart().StartsWith('#')));

        text.ShouldContain("EXPECTED_COMMIT");
        var early = text.IndexOf("$mode -eq 'Redeploy' -and $expectedCommit", StringComparison.Ordinal);
        var compare = text.IndexOf("Compare-PackageCommit -InfoCommit $info.commit", StringComparison.Ordinal);
        var write = text.IndexOf("$state.writeStarted = $true\n$state.result = 'Failed'", StringComparison.Ordinal);
        early.ShouldBeGreaterThan(0);
        early.ShouldBeLessThan(text.IndexOf("Get-AzSubscriptionId", StringComparison.Ordinal));
        compare.ShouldBeGreaterThan(early);
        compare.ShouldBeLessThan(write);
    }
}
