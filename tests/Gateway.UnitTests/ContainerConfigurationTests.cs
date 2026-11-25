using System.Text.RegularExpressions;

namespace Gateway.UnitTests;

/// <summary>The container properties of the four apps and the Images stage of the pipeline (FEAT-018 T9). Text checks only: no Docker, no Azure.</summary>
public sealed class ContainerConfigurationTests
{
    private static string Root
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AIAnimalFind.slnx")))
            {
                directory = directory.Parent;
            }

            return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
        }
    }

    public static TheoryData<string, string> Apps => new()
    {
        { "src/Services/Auth/Auth.Api/Auth.Api.csproj", "auth" },
        { "src/Services/Main/Main.Api/Main.Api.csproj", "main" },
        { "src/Gateway/Gateway.Api/Gateway.Api.csproj", "gateway" },
        { "src/Web/AIAnimalFind.Web/AIAnimalFind.Web.csproj", "web" },
    };

    [Theory]
    [MemberData(nameof(Apps))]
    [Trait("AC", "FEAT-018/US-1/S1")]
    public void Csproj_SetsTheContainerProperties_NonRoot_Port8080_NoDevelopmentSettings(string project, string name)
    {
        var text = File.ReadAllText(Path.Combine(Root, project));

        text.ShouldContain($"<ContainerRepository>aianimalfind/{name}</ContainerRepository>");
        text.ShouldContain("<ContainerBaseImage>mcr.microsoft.com/dotnet/aspnet:10.0</ContainerBaseImage>");
        text.ShouldContain("<ContainerPort>8080</ContainerPort>");
        text.ShouldContain("<ContainerUser>app</ContainerUser>");
        text.ShouldContain("<Content Update=\"appsettings.Development.json\" CopyToPublishDirectory=\"Never\" />");
        text.ShouldNotContain("latest");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-1/S2")]
    public void Pipeline_ImagesStage_RunsAfterCiOnMainOnly_TagsWithTheBuildId_AndHoldsNoSecret()
    {
        var yaml = File.ReadAllText(Path.Combine(Root, "azure-pipelines.yml"));

        Regex.IsMatch(yaml, @"- stage: CI\b").ShouldBeTrue();
        yaml.ShouldContain("- stage: Images");
        yaml.ShouldContain("dependsOn: CI");
        yaml.ShouldContain("eq(variables['Build.SourceBranch'], 'refs/heads/main')");
        yaml.ShouldContain("ne(variables['Build.Reason'], 'PullRequest')");
        yaml.ShouldContain("condition: eq(variables['AcrName'], '')");
        // Azure DevOps validates service connections before the run: the publish job is compiled in only when switched on.
        Regex.IsMatch(yaml, @"(?m)^  PublishImages: '(true|false)'\r?$").ShouldBeTrue(); // on since INFRA-010 run 2 (service connection exists)
        yaml.ShouldContain("${{ if eq(variables.PublishImages, 'true') }}:");
        yaml.IndexOf("${{ if eq(variables.PublishImages, 'true') }}:", StringComparison.Ordinal)
            .ShouldBeLessThan(yaml.IndexOf("azureSubscription: sc-aianimalfind-dev", StringComparison.Ordinal));
        yaml.ShouldContain("azureSubscription: sc-aianimalfind-dev");
        yaml.ShouldContain("ContainerImageTag=\"$(Build.BuildId)\"");
        yaml.ShouldContain("task.setsecret");
        yaml.ShouldContain("ACR_NAME: $(AcrName)");
        yaml.ShouldContain("ACR=\"$ACR_NAME\"");
        yaml.ShouldContain("^[a-z0-9]{5,50}$");
        yaml.ShouldNotContain("ACR=\"$(AcrName)\"");
        Regex.Count(yaml, "PublishContainer").ShouldBe(4);
        yaml.ShouldNotContain(":latest");
        yaml.ShouldNotContain("latest\"");
        Regex.IsMatch(yaml, @"(?i)password\s*[:=]\s*\S|\bpat\b\s*[:=]|accountkey|client_?secret").ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(Apps))]
    [Trait("AC", "FEAT-018/US-4/S6")]
    public void Appsettings_OfEveryApp_HoldNoSecretLookingKeyOrCredentialInAConnectionString(string project, string name)
    {
        _ = name;
        var folder = Path.GetDirectoryName(Path.Combine(Root, project))!;
        var files = Directory.EnumerateFiles(folder, "appsettings*.json").ToList();
        files.ShouldNotBeEmpty();

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            Regex.IsMatch(text, @"""[A-Za-z:]*(Password|Secret|ApiKey|AccountKey|SigningKey|PrivateKey)[A-Za-z:]*""\s*:\s*""[^""]+""", RegexOptions.IgnoreCase).ShouldBeFalse(file);
            Regex.IsMatch(text, @"(Password|User ID|Pwd|AccountKey|SharedAccessKey)\s*=", RegexOptions.IgnoreCase).ShouldBeFalse(file);
        }
    }
}
