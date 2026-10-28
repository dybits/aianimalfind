using System.Text.RegularExpressions;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The bootstrap email is personal data and lives only in an environment variable or on the command line: no configuration file of the
/// repository holds the key or any address next to it, and neither does the launch profile or the pipeline.
/// </summary>
public sealed class AppsettingsBootstrapTests
{
    private const string ApprovedGeocodingContact = "\"Contact\": \"mailto:20220547@student.ehu.lt\"";

    private static DirectoryInfo Repository()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AIAnimalFind.slnx")))
        {
            directory = directory.Parent;
        }

        return directory ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private static IEnumerable<string> ConfigurationFiles() =>
        Directory.EnumerateFiles(Path.Combine(Repository().FullName, "src"), "*.json", SearchOption.AllDirectories)
            .Where(path => Path.GetFileName(path).StartsWith("appsettings", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(path).Equals("launchSettings.json", StringComparison.OrdinalIgnoreCase))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void ConfigurationFiles_AreFound()
    {
        ConfigurationFiles().Select(Path.GetFileName).ShouldContain("appsettings.json");
        ConfigurationFiles().Select(Path.GetFileName).ShouldContain("appsettings.Development.json");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void ConfigurationFiles_NeverMentionTheBootstrapKeyInAnyForm()
    {
        foreach (var path in ConfigurationFiles())
        {
            var text = File.ReadAllText(path);

            text.ShouldNotContain("BootstrapAdminEmail", Case.Insensitive, Path.GetFileName(path));
            text.ShouldNotContain("RoleManagement__", Case.Insensitive, Path.GetFileName(path));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void ConfigurationFiles_ContainNoEmailAddressAtAll()
    {
        // The Google client id is the only identifier-like value; an address with an @ must not appear in a configuration file.
        foreach (var path in ConfigurationFiles())
        {
            // One address is committed on purpose: the project's public contact in Web's `Geocoding:Contact` (FEAT-008, Gate 2 decision of the
            // human). The Nominatim usage policy wants an identifying contact in the User-Agent; it is not a bootstrap or account address.
            var isWebDevelopment = path.EndsWith(Path.Combine("Web", "AIAnimalFind.Web", "appsettings.Development.json"), StringComparison.OrdinalIgnoreCase);
            var text = File.ReadAllText(path);
            if (isWebDevelopment)
            {
                text = text.Replace(ApprovedGeocodingContact, string.Empty, StringComparison.Ordinal);
            }
            // The other committed address is the sender of the system e-mails in Main (`Email:SenderAddress`, FEAT-011): a service
            // address such as DoNotReply@..., not a person's. It is removed here by key; any other address is still refused.
            text = Regex.Replace(text, @"(""Email""\s*:\s*\{[^{}]*?)""SenderAddress""\s*:\s*""[^""]*""", "$1");
            Regex.IsMatch(text, @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}").ShouldBeFalse(Path.GetFileName(path));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void PipelineAndLaunchProfile_DoNotSetTheBootstrapVariable()
    {
        var root = Repository().FullName;
        var pipeline = File.ReadAllText(Path.Combine(root, "azure-pipelines.yml"));

        pipeline.ShouldNotContain("BootstrapAdminEmail", Case.Insensitive);
        pipeline.ShouldNotContain("RoleManagement__", Case.Insensitive);
    }
}
