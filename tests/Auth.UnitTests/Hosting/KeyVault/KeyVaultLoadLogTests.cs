using Auth.Api.Hosting.KeyVault;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Auth.UnitTests.Hosting.KeyVault;

public sealed class KeyVaultLoadLogTests
{
    private const string Sentinel = "VALUE-SENTINEL-DO-NOT-LOG";

    private static KeyVaultLoadReport ReportOfALoadedVault()
    {
        var manager = new AllowListSecretManager(AuthSecrets.ConfigurationKeys, new FakeTimeProvider());
        manager.GetKey(new KeyVaultSecret("Jwt--SigningKey--PrivateKeyPem", Sentinel));
        manager.GetKey(new KeyVaultSecret("ConnectionStrings--AuthDb", Sentinel));
        return new KeyVaultLoadReport("kv-unit-test.vault.azure.net", manager.LoadedKeys);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S8")]
    [Trait("AC", "FEAT-002/US-1/S1")]
    public void LogKeyVaultLoaded_WritesEvent2201WithHostAndKeyNamesButNoValue()
    {
        var logger = new FakeLogger();

        KeyVaultLoggingExtensions.LogKeyVaultLoaded(logger, ReportOfALoadedVault());

        var record = logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(2201);
        record.Id.Name.ShouldBe("KeyVaultConfigurationLoaded");
        record.Level.ShouldBe(LogLevel.Information);
        record.Message.ShouldBe(
            "Loaded 2 secrets from Azure Key Vault kv-unit-test.vault.azure.net: Jwt:SigningKey:PrivateKeyPem, ConnectionStrings:AuthDb");
        record.Message.ShouldNotContain(Sentinel);
        record.StructuredState.ShouldNotBeNull().ShouldNotContain(pair => pair.Value != null && pair.Value.Contains(Sentinel, StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S8")]
    public void LogKeyVaultLoaded_NothingLoaded_StillReportsZero()
    {
        var logger = new FakeLogger();

        KeyVaultLoggingExtensions.LogKeyVaultLoaded(logger, new KeyVaultLoadReport("kv-unit-test.vault.azure.net", []));

        logger.Collector.GetSnapshot().ShouldHaveSingleItem().Message.ShouldStartWith("Loaded 0 secrets");
    }

    [Fact]
    public void LogCategory_IsTheKeyVaultNamespace()
    {
        KeyVaultLoggingExtensions.LogCategory.ShouldBe("Auth.Api.Hosting.KeyVault");
    }
}
