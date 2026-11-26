namespace Gateway.UnitTests.ContinuousDeployment;

public sealed class PwshRunnerTests
{
    [Fact]
    [Trait("AC", "FEAT-020/support")]
    public void Pwsh_IsAvailableOnTheAgent_WhenRunningInAzurePipelines()
    {
        if (Environment.GetEnvironmentVariable("TF_BUILD") is "True")
        {
            PwshRunner.Available.ShouldBeTrue("the Azure Pipelines agent must have pwsh, otherwise the CD tests would be skipped silently");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-020/support")]
    public void PwshRunner_PassesInputThroughEnvironment_AndReturnsStdout()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var result = PwshRunner.Run("[Console]::Out.Write($env:CD_TEST_INPUT)", "{\"a\":\"x;'y\"}");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("{\"a\":\"x;'y\"}");
    }
}
