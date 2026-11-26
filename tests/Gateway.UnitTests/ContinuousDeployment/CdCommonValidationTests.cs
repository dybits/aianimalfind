namespace Gateway.UnitTests.ContinuousDeployment;

public sealed class CdCommonValidationTests
{
    [Fact]
    [Trait("AC", "FEAT-020/US-6/S3")]
    public void RemoveCdLogCommands_StripsLoggingCommandsFromAzureText()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var inputs = new[] { "ok ##vso[task.setvariable variable=x]1", "##[error]boom", "## vso [build.addbuildtag]x", "plain text", "", "##vs##vso[o[task.setvariable variable=x]1" };
        var r = PwshRunner.RunCases("Remove-CdLogCommands -Text $c", inputs);

        var values = r.Select(x => x.TryGetProperty("value", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : "").ToList();
        values[0].ShouldBe("ok task.setvariable variable=x]1");
        values[1].ShouldBe("error]boom");
        values[2].ShouldBe("build.addbuildtag]x");
        values[3].ShouldBe("plain text");
        values[5]!.ShouldNotContain("##vso[", Case.Insensitive);
        values.ShouldAllBe(v => !v!.Contains("##", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-6/S3")]
    public void AzureTextIsFilteredBeforeItIsPrinted()
    {
        RepositoryFiles.Read("tools/cd/AzCli.ps1").ShouldContain("Remove-CdLogCommands -Text $first");
        var deploy = RepositoryFiles.Read("tools/cd/Deploy-ContainerApps.ps1");
        deploy.ShouldContain("$detail = Remove-CdLogCommands");
        deploy.ShouldContain("Rollout stopped by an error: $(Remove-CdLogCommands");
    }
}
