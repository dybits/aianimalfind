using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>ADR-0033: the image tag of the four apps is a required Bicep parameter, never silently reset (text checks).</summary>
public sealed class BicepImageTagTests
{
    [Fact]
    [Trait("AC", "FEAT-020/US-4/S4")]
    public void MainBicep_AppImageTag_HasNoDefault_AndRequiresAtLeastOneCharacter()
    {
        var text = RepositoryFiles.Read("infra/main.bicep");

        Regex.IsMatch(text, @"@minLength\(1\)\r?\nparam appImageTag string\r?\n").ShouldBeTrue();
        text.ShouldNotContain("param appImageTag string =");
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-4/S4")]
    public void MainBicep_MapsThePlaceholderSentinelOnce_AndAllFourAppsUseTheEffectiveTag()
    {
        var text = RepositoryFiles.Read("infra/main.bicep");

        Regex.Count(text, @"appImageTag == 'placeholder' \? '' : appImageTag").ShouldBe(1);
        Regex.Count(text, @"imageTag: effectiveImageTag").ShouldBe(4);
        Regex.Count(text, @"imageTag: appImageTag").ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-4/S4")]
    public void DevParameterFile_ReadsTheTagWithoutADefault()
    {
        var text = RepositoryFiles.Read("infra/env/dev.bicepparam");

        text.ShouldContain("param appImageTag = readEnvironmentVariable('AAF_IMAGE_TAG')");
        text.ShouldNotContain("readEnvironmentVariable('AAF_IMAGE_TAG',");
    }
}
