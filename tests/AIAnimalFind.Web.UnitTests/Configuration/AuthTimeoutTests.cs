using System.Text.Json.Nodes;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.UnitTests.TestSupport;

namespace AIAnimalFind.Web.UnitTests.Configuration;

/// <summary>
/// The delete call waits for the role lock (5 s), the password hash and the inline call to Main (10 s), so <c>AuthApi:Timeout</c> must stay at
/// 30 seconds or more (FEAT-010 architecture, Web). The default is 65 s and no shipped settings file may lower it.
/// </summary>
public sealed class AuthTimeoutTests
{
    private static readonly TimeSpan _minimum = TimeSpan.FromSeconds(30);

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Reliability")]
    public void Default_IsAtLeastThirtySeconds()
    {
        new AuthApiOptions().Timeout.ShouldBeGreaterThanOrEqualTo(_minimum);
        new AuthApiOptions().Timeout.ShouldBe(TimeSpan.FromSeconds(65));
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Reliability")]
    public void ShippedSettingsFiles_NeverSetAShorterAuthApiTimeout()
    {
        var files = Directory.EnumerateFiles(SourceTree.WebProject, "appsettings*.json", SearchOption.TopDirectoryOnly).ToList();
        files.ShouldNotBeEmpty();

        foreach (var path in files)
        {
            var timeout = JsonNode.Parse(File.ReadAllText(path))?["AuthApi"]?["Timeout"]?.GetValue<string>();
            if (timeout is not null)
            {
                TimeSpan.Parse(timeout, System.Globalization.CultureInfo.InvariantCulture).ShouldBeGreaterThanOrEqualTo(_minimum, Path.GetFileName(path));
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Reliability")]
    public void TheValidator_StillAllowsTheRangeThatContainsThirtySeconds()
    {
        AuthApiOptionsValidator.MinTimeout.ShouldBeLessThanOrEqualTo(_minimum);
        AuthApiOptionsValidator.MaxTimeout.ShouldBeGreaterThanOrEqualTo(_minimum);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Reliability")]
    public void TheAccountClient_UsesTheSharedAuthApiTimeout_NoSeparateKey()
    {
        var source = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Auth", "Account", "AuthAccountClient.cs"));

        source.ShouldContain("options.Value.Timeout");
        source.ShouldNotContain("IConfiguration");
    }
}
