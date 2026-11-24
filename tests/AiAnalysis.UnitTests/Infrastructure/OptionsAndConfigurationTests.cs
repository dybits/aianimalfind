using AiAnalysis.Application;
using AiAnalysis.Infrastructure;
using AiAnalysis.Infrastructure.Embeddings;
using AiAnalysis.Infrastructure.Identity;
using AiAnalysis.Infrastructure.Persistence;
using AiAnalysis.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;

namespace AiAnalysis.UnitTests.Infrastructure;

/// <summary>Option validation and the app-setting contract of INFRA-004 (<c>StateStorage</c>, <c>KeyVault:Uri</c>, <c>ConnectionStrings:AiDb</c>, <c>AzureOpenAI</c>).</summary>
public sealed class OptionsAndConfigurationTests
{
    private const string GoodConnection = "Server=tcp:sql-aianimalfind-dev-sdc2.database.windows.net,1433;Database=ai;Authentication=Active Directory Managed Identity;Encrypt=Strict;Connect Timeout=60";

    private static AiConnectionStringValidator Validator => new();

    // ---- connection string ----

    [Theory]
    [InlineData("Server=tcp:x.database.windows.net;Database=ai;Authentication=Active Directory Default;Encrypt=True")]
    [InlineData(GoodConnection)]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void ConnectionString_EntraOnly_IsAccepted(string value)
    {
        Validator.Validate(null, new AiDatabaseOptions { ConnectionString = value }).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null, "Missing required configuration")]
    [InlineData("", "Missing required configuration")]
    [InlineData("Server=x;Database=ai;User ID=sa;Authentication=Active Directory Default", "user id")]
    [InlineData("Server=x;Database=ai;UID=sa;Authentication=Active Directory Default", "user id")]
    [InlineData("Server=x;Database=ai;Password=hunter2;Authentication=Active Directory Default", "password")]
    [InlineData("Server=x;Database=ai;Pwd=hunter2;Authentication=Active Directory Default", "password")]
    [InlineData("Server=x;Database=ai;Integrated Security=true", "integrated security")]
    [InlineData("Server=x;Database=ai;Authentication=Sql Password", "Authentication")]
    [InlineData("Server=x;Database=ai", "Authentication")]
    [InlineData("Server=x;Database=ai;Authentication=Active Directory Default;Encrypt=false", "encryption")]
    [InlineData("this is not a connection string", "not a valid")]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void ConnectionString_WithACredentialOrWeakSetting_FailsAndNeverEchoesTheValue(string? value, string expected)
    {
        var result = Validator.Validate(null, new AiDatabaseOptions { ConnectionString = value });

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("ConnectionStrings:AiDb");
        result.FailureMessage.ShouldContain(expected, Case.Insensitive);
        result.FailureMessage.ShouldNotContain("hunter2");
        result.FailureMessage.ShouldNotContain("sa;");
    }

    // ---- storage ----

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S5")]
    public void StateStorage_TheBicepContract_IsAccepted()
    {
        new StateStorageOptionsValidator().Validate(null, new StateStorageOptions { BlobServiceUri = "https://staianimalfinddevsdc2.blob.core.windows.net/" }).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://staianimalfinddevsdc2.blob.core.windows.net/")]
    [InlineData("https://evil.example.com/")]
    [InlineData("https://user:key@staianimalfinddevsdc2.blob.core.windows.net/")]
    [InlineData("https://staianimalfinddevsdc2.blob.core.windows.net/container")]
    [InlineData("https://staianimalfinddevsdc2.blob.core.windows.net/?sig=abc")]
    [InlineData("https://.blob.core.windows.net/")]
    [Trait("AC", "FEAT-007/US-5/S5")]
    public void StateStorage_BadEndpoints_FailWithoutEchoingTheValue(string? uri)
    {
        var result = new StateStorageOptionsValidator().Validate(null, new StateStorageOptions { BlobServiceUri = uri });

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("StateStorage:blobServiceUri");
        if (uri is { Length: > 0 })
        {
            result.FailureMessage.ShouldNotContain(uri);
        }
    }

    [Fact]
    public void StateStorage_BadContainerName_Fails()
    {
        new StateStorageOptionsValidator().Validate(null, new StateStorageOptions { BlobServiceUri = "https://a.blob.core.windows.net/", PhotosContainer = "../photos" }).Failed.ShouldBeTrue();
    }

    [Theory]
    [InlineData("stfnaianimalfinddevsdc2", true)]
    [InlineData("", false)]
    [InlineData("Has-Dash", false)]
    [InlineData("ab", false)]
    public void FunctionStorage_AccountName(string account, bool valid)
    {
        new FunctionStorageOptionsValidator().Validate(null, new FunctionStorageOptions { AccountName = account }).Succeeded.ShouldBe(valid);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S6")]
    public void DeadLetterStorage_TheInfra005Contract_IsAccepted()
    {
        new DeadLetterStorageOptionsValidator().Validate(null, new DeadLetterStorageOptions { BlobServiceUri = "https://stdlaianimalfinddevsdc2.blob.core.windows.net/" }).Succeeded.ShouldBeTrue();
        new DeadLetterStorageOptions().ContainerName.ShouldBe("eventgrid-deadletter");
    }

    [Theory]
    [InlineData(null, "eventgrid-deadletter")]
    [InlineData("http://a.blob.core.windows.net/", "eventgrid-deadletter")]
    [InlineData("https://evil.example.com/", "eventgrid-deadletter")]
    [InlineData("https://a.blob.core.windows.net/?sv=1&sig=secret", "eventgrid-deadletter")]
    [InlineData("https://a.blob.core.windows.net/", "../x")]
    [InlineData("https://a.blob.core.windows.net/", "")]
    [Trait("AC", "FEAT-007/US-5/S6")]
    public void DeadLetterStorage_BadValues_FailNamingOnlyTheKey(string? uri, string container)
    {
        var result = new DeadLetterStorageOptionsValidator().Validate(null, new DeadLetterStorageOptions { BlobServiceUri = uri, ContainerName = container });

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("DeadLetterStorage:");
        result.FailureMessage.ShouldNotContain("secret");
        result.FailureMessage.ShouldNotContain("evil");
    }

    // ---- Azure OpenAI ----

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void AzureOpenAi_TheBicepContract_IsAccepted()
    {
        new AzureOpenAiOptionsValidator().Validate(null, new AzureOpenAiOptions { Endpoint = "https://oai-aianimalfind-dev-sdc2.openai.azure.com/", EmbeddingDeployment = "text-embedding-3-small" }).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null, "text-embedding-3-small")]
    [InlineData("http://oai.openai.azure.com/", "text-embedding-3-small")]
    [InlineData("https://api.openai.com/", "text-embedding-3-small")]
    [InlineData("https://oai.openai.azure.com/?key=abc", "text-embedding-3-small")]
    [InlineData("https://oai.openai.azure.com/", " ")]
    public void AzureOpenAi_BadSettings_Fail(string? endpoint, string deployment)
    {
        var result = new AzureOpenAiOptionsValidator().Validate(null, new AzureOpenAiOptions { Endpoint = endpoint, EmbeddingDeployment = deployment });

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldNotContain("abc");
    }

    // ---- credential chain (ADR-0008) ----

    [Theory]
    [InlineData("Development", new[] { AzureCredentialKind.AzureCli })]
    [InlineData("Production", new[] { AzureCredentialKind.AzureCli, AzureCredentialKind.ManagedIdentitySystemAssigned })]
    [InlineData("Staging", new[] { AzureCredentialKind.AzureCli, AzureCredentialKind.ManagedIdentitySystemAssigned })]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void CredentialPlan_IsTheExplicitChain_NeverTheDefaultCredential(string environment, AzureCredentialKind[] expected)
    {
        AzureCredentialFactory.Plan(Mock.Of<IHostEnvironment>(e => e.EnvironmentName == environment)).ShouldBe(expected);
        Enum.GetNames<AzureCredentialKind>().ShouldBe(["AzureCli", "ManagedIdentitySystemAssigned"]);
    }

    // ---- composition ----

    private static ServiceProvider Provider(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAiAnalysis(configuration, Mock.Of<IHostEnvironment>(e => e.EnvironmentName == "Production"));
        return services.BuildServiceProvider();
    }

    private static Dictionary<string, string?> AppSettings() => new()
    {
        ["StateStorage:blobServiceUri"] = "https://staianimalfinddevsdc2.blob.core.windows.net/",
        ["AzureWebJobsStorage:accountName"] = "stfnaianimalfinddevsdc2",
        ["DeadLetterStorage:blobServiceUri"] = "https://stdlaianimalfinddevsdc2.blob.core.windows.net/",
        ["ConnectionStrings:AiDb"] = GoodConnection,
        ["AzureOpenAI:Endpoint"] = "https://oai-aianimalfind-dev-sdc2.openai.azure.com/",
        ["AzureOpenAI:EmbeddingDeployment"] = "text-embedding-3-small",
        ["Anthropic:ApiKey"] = "UNSET",
    };

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void Composition_WithTheInfra004AppSettings_ResolvesTheHandlersAndEveryOptionValidates()
    {
        using var provider = Provider(AppSettings());
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<AiAnalysis.Application.Reconcile.ReconcileListingHandler>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<AiAnalysis.Application.Maintenance.DailyMaintenanceHandler>().ShouldNotBeNull();
        provider.GetRequiredService<IOptions<AiOptions>>().Value.Enabled.ShouldBeTrue();
        provider.GetRequiredService<IOptions<AnthropicKeyOptions>>().Value.IsMissing.ShouldBeTrue();
        var contextExtractor = provider.GetRequiredService<AiAnalysis.Application.Abstractions.IAuthorContextExtractor>();
        contextExtractor.PromptVersion.ShouldBe("context-v1");
        provider.GetRequiredService<AiAnalysis.Application.Abstractions.ITraitExtractor>().PromptVersion.ShouldBe("traits-v1");
        scope.ServiceProvider.GetRequiredService<AiAnalysis.Application.Chain.AnalysisChainRunner>().ShouldNotBeNull();
        provider.GetRequiredService<IOptions<StateStorageOptions>>().Value.BlobServiceUri.ShouldNotBeNull();
        provider.GetRequiredService<IOptions<AiDatabaseOptions>>().Value.ConnectionString.ShouldBe(GoodConnection);
    }

    [Theory]
    [InlineData("StateStorage:blobServiceUri")]
    [InlineData("AzureWebJobsStorage:accountName")]
    [InlineData("DeadLetterStorage:blobServiceUri")]
    [InlineData("ConnectionStrings:AiDb")]
    [InlineData("AzureOpenAI:Endpoint")]
    [InlineData("AzureOpenAI:EmbeddingDeployment")]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void Composition_ARequiredSettingMissing_FailsNamingOnlyThatKey(string key)
    {
        var settings = AppSettings();
        settings.Remove(key);
        using var provider = Provider(settings);

        var failure = Should.Throw<OptionsValidationException>(() =>
        {
            provider.GetRequiredService<IOptions<StateStorageOptions>>().Value.ToString();
            provider.GetRequiredService<IOptions<FunctionStorageOptions>>().Value.ToString();
            provider.GetRequiredService<IOptions<DeadLetterStorageOptions>>().Value.ToString();
            provider.GetRequiredService<IOptions<AiDatabaseOptions>>().Value.ToString();
            provider.GetRequiredService<IOptions<AzureOpenAiOptions>>().Value.ToString();
        });

        failure.Message.ShouldContain(key.Replace("ConnectionStrings:AiDb", "ConnectionStrings:AiDb", StringComparison.Ordinal), Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void Composition_AMissingAnthropicKey_IsNotAStartupFailure()
    {
        var settings = AppSettings();
        settings.Remove("Anthropic:ApiKey");
        using var provider = Provider(settings);

        provider.GetRequiredService<IOptions<AnthropicKeyOptions>>().Value.IsMissing.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void Composition_ADatabaseStringWithAPassword_FailsStartupWithoutThePassword()
    {
        var settings = AppSettings();
        settings["ConnectionStrings:AiDb"] = GoodConnection + ";Password=hunter2";
        using var provider = Provider(settings);

        var failure = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<AiDatabaseOptions>>().Value.ToString());

        failure.Message.ShouldContain("ConnectionStrings:AiDb");
        failure.Message.ShouldNotContain("hunter2");
    }
}
