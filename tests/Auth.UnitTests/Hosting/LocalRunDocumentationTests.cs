using System.Text.RegularExpressions;
using Shouldly;

namespace Auth.UnitTests.Hosting;

/// <summary>FEAT-019 US-3: the local-run documents describe Auth on LocalDB and contain no secret (text checks, no network).</summary>
public sealed class LocalRunDocumentationTests
{
    private static string Read(string relativePath)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AIAnimalFind.slnx")))
        {
            directory = directory.Parent;
        }

        return File.ReadAllText(Path.Combine(directory!.FullName, relativePath));
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("contracts/getting-started.md")]
    [Trait("AC", "FEAT-019/US-3/S1")]
    public void Document_DescribesAuthOnLocalDb(string path)
    {
        var text = Read(path);

        text.ShouldContain("LocalDB");
        text.ShouldContain("Auth");
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("contracts/getting-started.md")]
    [Trait("AC", "FEAT-019/US-3/S2")]
    public void Document_DoesNotSayLocalAuthReachesAzureSqlWithAzLogin(string path)
    {
        var text = Read(path);

        text.ShouldNotContain("connects to the Azure SQL development database with your identity");
        text.ShouldNotContain("SQL uses the same identity");
        text.ShouldNotContain("the services read at start (Key Vault, Azure SQL, Blob Storage, through `az login`)");
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("contracts/getting-started.md")]
    [Trait("AC", "FEAT-019/US-3/S2")]
    public void Document_StillSaysOtherSecretsComeFromTheVaultViaAzLogin(string path)
    {
        var text = Read(path);

        text.ShouldContain("az login");
        text.ShouldContain("Key Vault");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-3/S3")]
    public void Readme_TellsWhatToInstallAndWhichErrorToExpectWithoutLocalDb()
    {
        var text = Read("README.md");

        text.ShouldContain("sqllocaldb info");
        text.ShouldContain("Without it Auth.Api stops at start with a SQL connection error");
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("contracts/getting-started.md")]
    [Trait("AC", "FEAT-019/US-3/S4")]
    public void Document_HasNoCredentialedConnectionStringOrKey(string path)
    {
        // The README documents its own secret-scan patterns (M16); those lines are not secrets.
        var lines = Read(path).Split('\n').Where(line => !line.Contains("git grep", StringComparison.Ordinal));
        var text = string.Join('\n', lines);

        Regex.IsMatch(text, @"(?i)(user id|uid)\s*=\s*[^\s;`]+").ShouldBeFalse();
        Regex.IsMatch(text, @"(?i)\b(password|pwd)\s*=\s*[A-Za-z0-9_!@#$%^&*]+").ShouldBeFalse();
        text.ShouldNotContain("AccountKey=");
        text.ShouldNotContain("BEGIN PRIVATE KEY");
        Regex.IsMatch(text, @"eyJ[A-Za-z0-9_-]{10,}\.").ShouldBeFalse();
    }
}
