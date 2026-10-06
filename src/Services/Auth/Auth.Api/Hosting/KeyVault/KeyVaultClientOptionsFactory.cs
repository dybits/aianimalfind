using Azure.Core;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Security.KeyVault.Secrets;

namespace Auth.Api.Hosting.KeyVault;

/// <summary>Builds the (offline, contact-free) option objects of the vault client and provider, so they can be unit-tested.</summary>
internal static class KeyVaultClientOptionsFactory
{
    /// <summary>Bounded retries: a start-up against an unreachable vault fails within about half a minute.</summary>
    public static SecretClientOptions Create() => new()
    {
        Retry =
        {
            Mode = RetryMode.Exponential,
            MaxRetries = 2,
            Delay = TimeSpan.FromSeconds(1),
            MaxDelay = TimeSpan.FromSeconds(4),
            NetworkTimeout = TimeSpan.FromSeconds(10),
        },
        Diagnostics =
        {
            IsLoggingContentEnabled = false,
        },
    };

    /// <summary>Allow-list manager; secrets are read once (no reload: the key provider and JWT parameters are built once anyway).</summary>
    public static AzureKeyVaultConfigurationOptions CreateProviderOptions(KeyVaultSecretManager manager) => new()
    {
        Manager = manager,
        ReloadInterval = null,
    };
}
