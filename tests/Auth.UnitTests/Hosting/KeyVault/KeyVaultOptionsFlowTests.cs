using Auth.Api.Hosting.KeyVault;
using Auth.Infrastructure;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Azure.Core;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Hosting.KeyVault;

/// <summary>Values that the (fake) vault provides reach the normal Options classes; the business code knows nothing of the vault.</summary>
public sealed class KeyVaultOptionsFlowTests
{
    private const string PemKey = "Jwt:SigningKey:PrivateKeyPem";
    private const string ConnectionKey = "ConnectionStrings:AuthDb";

    private static ConfigurationManager Configure(IReadOnlyDictionary<string, string?> vaultValues)
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["KeyVault:Uri"] = "https://kv-unit-test.vault.azure.net/",
            ["Jwt:Issuer"] = TestSigningKeys.Issuer,
            ["Erasure:MainBaseUrl"] = "https://main.test",
            ["Erasure:ServiceTokenAudience"] = "aianimalfind-main-internal",
            ["Erasure:RetryBackoff:0"] = "00:01:00",
        });

        var connector = new Mock<IKeyVaultConfigurationConnector>(MockBehavior.Strict);
        connector
            .Setup(c => c.Add(It.IsAny<IConfigurationBuilder>(), It.IsAny<Uri>(), It.IsAny<TokenCredential>(), It.IsAny<KeyVaultSecretManager>()))
            .Callback<IConfigurationBuilder, Uri, TokenCredential, KeyVaultSecretManager>((builder, _, _, manager) =>
            {
                // Like the real provider: only secrets that the manager's allow-list accepts are loaded.
                var loaded = new Dictionary<string, string?>();
                foreach (var (key, value) in vaultValues)
                {
                    var secretName = key.Replace(":", "--", StringComparison.Ordinal);
                    if (manager.Load(new SecretProperties(secretName) { Enabled = true }))
                    {
                        loaded[manager.GetKey(new KeyVaultSecret(secretName, "placeholder"))] = value;
                    }
                }

                builder.Add(new FakeVaultConfigurationSource(loaded));
            });
        connector
            .Setup(c => c.IsVaultProvider(It.IsAny<IConfigurationProvider>()))
            .Returns<IConfigurationProvider>(provider => provider is FakeVaultConfigurationProvider);

        KeyVaultSetup.AddAuthKeyVault(
            configuration,
            Mock.Of<IHostEnvironment>(e => e.EnvironmentName == "Development"),
            connector.Object,
            _ => new Mock<TokenCredential>(MockBehavior.Strict).Object,
            new FakeTimeProvider());
        return configuration;
    }

    private static ServiceProvider Provider(ConfigurationManager configuration)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthInfrastructure(configuration);
        return services.BuildServiceProvider();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S2")]
    [Trait("AC", "FEAT-002/US-1/S1")]
    public void VaultValues_FlowIntoTheOptions()
    {
        var pem = TestSigningKeys.ActivePrivatePem;
        using var provider = Provider(Configure(new Dictionary<string, string?>
        {
            [PemKey] = pem,
            [ConnectionKey] = TestConfiguration.UnusedConnectionString,
        }));

        provider.GetRequiredService<IOptions<JwtOptions>>().Value.SigningKey.PrivateKeyPem.ShouldBe(pem);
        provider.GetRequiredService<IOptions<AuthDatabaseOptions>>().Value.ConnectionString.ShouldBe(TestConfiguration.UnusedConnectionString);
        Should.NotThrow(provider.GetRequiredService<IStartupValidator>().Validate);
    }

    [Theory]
    [InlineData(PemKey, "Jwt--SigningKey--PrivateKeyPem")]
    [InlineData(ConnectionKey, "ConnectionStrings--AuthDb")]
    [Trait("AC", "FEAT-002/US-1/S4")]
    public void SecretMissingInTheVault_StartupValidationFailsNamingTheKeyAndTheSecretButNoValue(string missingKey, string secretName)
    {
        var values = new Dictionary<string, string?>
        {
            [PemKey] = TestSigningKeys.ActivePrivatePem,
            [ConnectionKey] = TestConfiguration.UnusedConnectionString,
        };
        values.Remove(missingKey);
        using var provider = Provider(Configure(values));

        var exception = Should.Throw<OptionsValidationException>(provider.GetRequiredService<IStartupValidator>().Validate);

        exception.Message.ShouldContain(missingKey);
        exception.Message.ShouldContain(secretName);
        exception.Message.ShouldNotContain("MII");
        exception.Message.ShouldNotContain("PRIVATE KEY");
        exception.Message.ShouldNotContain("Server=");
    }
}
