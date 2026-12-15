using AiAnalysis.Infrastructure.KeyVault;
using Azure.Core;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Moq;

namespace AiAnalysis.UnitTests.Infrastructure;

/// <summary>ADR-0008 for the AI service: explicit vault URI, allow-list, exclusive source, fail closed, no value in any message.</summary>
public sealed class KeyVaultSetupTests
{
    private const string VaultUri = "https://kv-aianimalfind-dev-sdc3.vault.azure.net/";
    private const string Secret = "test-secret-value-not-a-real-key";

    private static readonly DateTimeOffset _now = new(2026, 10, 20, 10, 0, 0, TimeSpan.Zero);

    private static IHostEnvironment Environment() => Mock.Of<IHostEnvironment>(e => e.EnvironmentName == "Development");

    private static ConfigurationManager Configuration(string? vault = VaultUri, Dictionary<string, string?>? extra = null)
    {
        var configuration = new ConfigurationManager();
        var values = new Dictionary<string, string?>(extra ?? []);
        if (vault is not null)
        {
            values["KeyVault:Uri"] = vault;
        }

        configuration.AddInMemoryCollection(values);
        return configuration;
    }

    private static IKeyVaultConfigurationConnector Connector(Func<string, KeyVaultSecret?> secrets, List<string>? asked = null)
    {
        var connector = new Mock<IKeyVaultConfigurationConnector>();
        connector.Setup(c => c.Add(It.IsAny<IConfigurationBuilder>(), It.IsAny<Uri>(), It.IsAny<TokenCredential>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<TimeProvider>()))
            .Callback<IConfigurationBuilder, Uri, TokenCredential, IReadOnlyList<string>, TimeProvider>((builder, _, _, keys, time) =>
                builder.Add(new NamedSecretsConfigurationSource(keys, name => { asked?.Add(name); return secrets(name); }, time)));
        connector.Setup(c => c.IsVaultProvider(It.IsAny<IConfigurationProvider>())).Returns<IConfigurationProvider>(provider => provider is NamedSecretsConfigurationProvider);
        return connector.Object;
    }

    private static KeyVaultSecret AnthropicSecret(string value = Secret, bool enabled = true, DateTimeOffset? notBefore = null, DateTimeOffset? expires = null)
    {
        var properties = new SecretProperties("Anthropic--ApiKey") { Enabled = enabled, NotBefore = notBefore, ExpiresOn = expires };
        return SecretModelFactory.KeyVaultSecret(properties, value);
    }

    private static KeyVaultLoadReport Add(ConfigurationManager configuration, IKeyVaultConfigurationConnector connector) =>
        KeyVaultSetup.AddAiKeyVault(configuration, Environment(), connector, _ => Mock.Of<TokenCredential>(), new Microsoft.Extensions.Time.Testing.FakeTimeProvider(_now));

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void AddAiKeyVault_ReadsOnlyTheAllowListedSecretByName_AndMapsItToTheConfigKey()
    {
        var asked = new List<string>();
        var configuration = Configuration();

        var report = Add(configuration, Connector(_ => AnthropicSecret(), asked));

        asked.ShouldBe(["Anthropic--ApiKey"]);
        configuration["Anthropic:ApiKey"].ShouldBe(Secret);
        report.ConfigurationKeys.ShouldBe(["Anthropic:ApiKey"]);
        report.VaultHost.ShouldBe("kv-aianimalfind-dev-sdc3.vault.azure.net");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void AddAiKeyVault_ThePlaceholderValue_IsLoadedLikeAnyOtherValue()
    {
        var configuration = Configuration();

        Add(configuration, Connector(_ => AnthropicSecret("UNSET")));

        configuration["Anthropic:ApiKey"].ShouldBe("UNSET");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void AddAiKeyVault_SecretMissingInTheVault_LeavesTheKeyAbsent()
    {
        var configuration = Configuration();

        var report = Add(configuration, Connector(_ => null));

        configuration["Anthropic:ApiKey"].ShouldBeNull();
        report.ConfigurationKeys.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false, null, null)]
    [InlineData(true, "2026-10-21T00:00:00Z", null)]
    [InlineData(true, null, "2026-10-19T00:00:00Z")]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void AddAiKeyVault_DisabledNotYetValidOrExpiredSecrets_AreIgnored(bool enabled, string? notBefore, string? expires)
    {
        var configuration = Configuration();

        Add(configuration, Connector(_ => AnthropicSecret(enabled: enabled, notBefore: notBefore is null ? null : DateTimeOffset.Parse(notBefore, null, System.Globalization.DateTimeStyles.AssumeUniversal), expires: expires is null ? null : DateTimeOffset.Parse(expires, null, System.Globalization.DateTimeStyles.AssumeUniversal))));

        configuration["Anthropic:ApiKey"].ShouldBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://kv-x.vault.azure.net/")]
    [InlineData("https://kv-x.example.com/")]
    [InlineData("https://user:pw@kv-x.vault.azure.net/")]
    [InlineData("https://.vault.azure.net/")]
    [InlineData("https://kv-x.vault.azure.net/secrets")]
    [InlineData("https://kv-x.vault.azure.net/?x=1")]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void AddAiKeyVault_MissingOrInvalidUri_FailsBeforeAnythingContactsAzureAndNamesTheKeyOnly(string? uri)
    {
        var connector = new Mock<IKeyVaultConfigurationConnector>(MockBehavior.Strict);
        var credentialCreated = false;

        var exception = Should.Throw<KeyVaultStartupException>(() => KeyVaultSetup.AddAiKeyVault(
            Configuration(uri),
            Environment(),
            connector.Object,
            _ =>
            {
                credentialCreated = true;
                return Mock.Of<TokenCredential>();
            },
            TimeProvider.System));

        exception.Message.ShouldContain("KeyVault:Uri");
        if (!string.IsNullOrEmpty(uri))
        {
            exception.Message.ShouldNotContain(uri);
        }

        credentialCreated.ShouldBeFalse();
        connector.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void AddAiKeyVault_TheKeyAlsoInAnotherSource_FailsStartupWithoutThePlaceholderOrValue()
    {
        var configuration = Configuration(extra: new() { ["Anthropic:ApiKey"] = "from-appsettings-value" });

        var exception = Should.Throw<KeyVaultStartupException>(() => Add(configuration, Connector(_ => AnthropicSecret())));

        exception.Message.ShouldContain("Anthropic:ApiKey");
        exception.Message.ShouldContain("Anthropic--ApiKey");
        exception.Message.ShouldNotContain("from-appsettings-value");
        exception.Message.ShouldNotContain(Secret);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void AddAiKeyVault_TheKeyInTheEnvironmentOrOnTheCommandLine_FailsStartup()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["KeyVault:Uri"] = VaultUri });
        configuration.AddCommandLine(["--Anthropic:ApiKey=cli-value"]);

        var exception = Should.Throw<KeyVaultStartupException>(() => Add(configuration, Connector(_ => null)));

        exception.Message.ShouldContain("command line");
        exception.Message.ShouldNotContain("cli-value");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void AddAiKeyVault_VaultFailure_IsMappedToAValueFreeMessage()
    {
        var connector = new Mock<IKeyVaultConfigurationConnector>();
        connector.Setup(c => c.Add(It.IsAny<IConfigurationBuilder>(), It.IsAny<Uri>(), It.IsAny<TokenCredential>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<TimeProvider>()))
            .Throws(new Azure.RequestFailedException(403, "Caller " + Secret + " is not allowed", "Forbidden", null));

        var exception = Should.Throw<KeyVaultStartupException>(() => Add(Configuration(), connector.Object));

        exception.Message.ShouldContain("403");
        exception.Message.ShouldContain("kv-aianimalfind-dev-sdc3.vault.azure.net");
        exception.Message.ShouldNotContain(Secret);
        exception.InnerException.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void AddAiKeyVault_UnknownFailure_PropagatesUnchanged()
    {
        var connector = new Mock<IKeyVaultConfigurationConnector>();
        connector.Setup(c => c.Add(It.IsAny<IConfigurationBuilder>(), It.IsAny<Uri>(), It.IsAny<TokenCredential>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<TimeProvider>()))
            .Throws(new InvalidOperationException("bug"));

        Should.Throw<InvalidOperationException>(() => Add(Configuration(), connector.Object));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void EnsureVaultIsLastSource_AnotherSourceAddedAfterTheVault_Fails()
    {
        var configuration = Configuration();
        var report = Add(configuration, Connector(_ => AnthropicSecret()));
        KeyVaultSetup.EnsureVaultIsLastSource(configuration, report);

        configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Anthropic:ApiKey"] = "override" });

        Should.Throw<KeyVaultStartupException>(() => KeyVaultSetup.EnsureVaultIsLastSource(configuration, report))
            .Message.ShouldNotContain("override");
    }

    [Fact]
    public void LoadReport_DoesNotPrintTheProviderOrAnyValue()
    {
        var report = Add(Configuration(), Connector(_ => AnthropicSecret()));

        report.ToString().ShouldNotContain(Secret);
    }

    [Fact]
    public void SecretNames_FollowTheColonToDoubleHyphenRule()
    {
        KeyVaultSecretName.FromConfigurationKey("Anthropic:ApiKey").ShouldBe("Anthropic--ApiKey");
        AiSecrets.ConfigurationKeys.ShouldBe(["Anthropic:ApiKey"]);
    }

    [Fact]
    public void ClientOptions_AreBoundedAndNeverLogContent()
    {
        var options = KeyVaultClientOptionsFactory.Create();

        options.Retry.MaxRetries.ShouldBe(2);
        options.Diagnostics.IsLoggingContentEnabled.ShouldBeFalse();
    }
}
