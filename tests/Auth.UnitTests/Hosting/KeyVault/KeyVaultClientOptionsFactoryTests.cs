using Auth.Api.Hosting.KeyVault;
using Azure.Core;
using Microsoft.Extensions.Time.Testing;

namespace Auth.UnitTests.Hosting.KeyVault;

/// <summary>Only option objects are built here; no client is created and nothing contacts Azure.</summary>
public sealed class KeyVaultClientOptionsFactoryTests
{
    [Fact]
    [Trait("AC", "FEAT-002/US-1/S5")]
    public void Create_RetriesAreBoundedSoAnUnreachableVaultFailsQuickly()
    {
        var options = KeyVaultClientOptionsFactory.Create();

        options.Retry.Mode.ShouldBe(RetryMode.Exponential);
        options.Retry.MaxRetries.ShouldBe(2);
        options.Retry.Delay.ShouldBe(TimeSpan.FromSeconds(1));
        options.Retry.MaxDelay.ShouldBe(TimeSpan.FromSeconds(4));
        options.Retry.NetworkTimeout.ShouldBe(TimeSpan.FromSeconds(10));
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S8")]
    public void Create_ContentLoggingIsOff()
    {
        KeyVaultClientOptionsFactory.Create().Diagnostics.IsLoggingContentEnabled.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S1")]
    public void CreateProviderOptions_UsesTheGivenManagerAndNeverReloads()
    {
        var manager = new AllowListSecretManager(AuthSecrets.ConfigurationKeys, new FakeTimeProvider());

        var options = KeyVaultClientOptionsFactory.CreateProviderOptions(manager);

        options.Manager.ShouldBeSameAs(manager);
        options.ReloadInterval.ShouldBeNull();
    }
}
