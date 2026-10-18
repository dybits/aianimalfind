using System.Diagnostics.CodeAnalysis;
using AiAnalysis.Application;
using AiAnalysis.Infrastructure.Identity;
using Azure;
using Azure.Core;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace AiAnalysis.Infrastructure.KeyVault;

/// <summary>
/// The configuration keys the AI service reads from Azure Key Vault and that no other configuration source may hold (ADR-0008).
/// A key is added here when a feature introduces a new secret.
/// </summary>
internal static class AiSecrets
{
    /// <summary>The secret configuration keys (colon form). The vault secret name is derived by <see cref="KeyVaultSecretName"/>.</summary>
    public static IReadOnlyList<string> ConfigurationKeys { get; } = [AnthropicKeyOptions.ApiKeyKey];
}

/// <summary>The one rule that maps a configuration key to its Key Vault secret name: the separator <c>:</c> becomes <c>--</c>.</summary>
internal static class KeyVaultSecretName
{
    public static string FromConfigurationKey(string configurationKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationKey);

        return configurationKey.Replace(":", "--", StringComparison.Ordinal);
    }
}

/// <summary>
/// The seam to the vault: the only place that talks to Azure. Unit tests replace it with a mock, so no test builds a real client or credential.
/// </summary>
internal interface IKeyVaultConfigurationConnector
{
    /// <summary>Adds the provider that reads exactly the named secrets (one GET each, no listing; loads synchronously, once).</summary>
    void Add(IConfigurationBuilder builder, Uri vaultUri, TokenCredential credential, IReadOnlyList<string> secretNames, TimeProvider timeProvider);

    /// <summary>Tells whether a configuration provider is the one added by <see cref="Add"/>.</summary>
    bool IsVaultProvider(IConfigurationProvider provider);
}

/// <summary>
/// The real connector. The function's identity holds <c>Key Vault Secrets User</c> on the one secret only (not on the vault, which also holds
/// Auth's signing key), so the vault cannot be listed: each allow-listed secret is read by name. A missing secret leaves its key absent (the
/// service then reports "key missing"); a secret that is disabled or outside its validity window counts as absent.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Only class that creates a SecretClient and contacts Azure; verified by the live session.")]
internal sealed class AzureKeyVaultConfigurationConnector : IKeyVaultConfigurationConnector
{
    public void Add(IConfigurationBuilder builder, Uri vaultUri, TokenCredential credential, IReadOnlyList<string> secretNames, TimeProvider timeProvider)
    {
        var client = new SecretClient(vaultUri, credential, KeyVaultClientOptionsFactory.Create());
        builder.Add(new NamedSecretsConfigurationSource(
            secretNames,
            name =>
            {
                try
                {
                    return client.GetSecret(name).Value;
                }
                catch (RequestFailedException exception) when (exception.Status == 404)
                {
                    return null;
                }
            },
            timeProvider));
    }

    public bool IsVaultProvider(IConfigurationProvider provider) => provider is NamedSecretsConfigurationProvider;
}

/// <summary>Builds the (offline, contact-free) option objects of the vault client, so they can be unit-tested.</summary>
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
}

/// <summary>A configuration source that reads exactly the named secrets, once, at start-up. Never reloads.</summary>
internal sealed class NamedSecretsConfigurationSource(IReadOnlyList<string> configurationKeys, Func<string, KeyVaultSecret?> getSecret, TimeProvider timeProvider) : IConfigurationSource
{
    public IConfigurationProvider Build(IConfigurationBuilder builder) =>
        new NamedSecretsConfigurationProvider(configurationKeys, getSecret, timeProvider);
}

/// <summary>
/// Loads only the declared secrets, and only when they are usable: enabled and inside their validity window. A vault secret can therefore
/// never inject or override a non-secret configuration key (ADR-0008). Records the keys it loaded (names only).
/// </summary>
internal sealed class NamedSecretsConfigurationProvider(IReadOnlyList<string> configurationKeys, Func<string, KeyVaultSecret?> getSecret, TimeProvider timeProvider) : ConfigurationProvider
{
    private readonly List<string> _loadedKeys = [];

    /// <summary>The configuration keys that were loaded from the vault (names only), in load order.</summary>
    public IReadOnlyList<string> LoadedKeys => _loadedKeys;

    public override void Load()
    {
        var now = timeProvider.GetUtcNow();
        foreach (var key in configurationKeys)
        {
            var secret = getSecret(KeyVaultSecretName.FromConfigurationKey(key));
            if (secret is null || !IsUsable(secret.Properties, now))
            {
                continue;
            }

            Data[key] = secret.Value;
            _loadedKeys.Add(key);
        }
    }

    private static bool IsUsable(SecretProperties properties, DateTimeOffset now) =>
        properties.Enabled != false
        && (properties.NotBefore is null || properties.NotBefore <= now)
        && (properties.ExpiresOn is null || properties.ExpiresOn > now);
}

/// <summary>
/// Adds Azure Key Vault as the source of the AI service's secrets (ADR-0007, ADR-0008). Must be the first thing after the builder is created,
/// before logging or services read configuration. Every failure is fail-closed with one value-free message.
/// </summary>
public static class KeyVaultSetup
{
    /// <summary>
    /// Reads the vault named by <c>KeyVault:Uri</c> with the explicit credential chain (Azure CLI in Development, plus the system-assigned
    /// managed identity elsewhere), then checks that no other source holds a secret key.
    /// </summary>
    /// <returns>What was loaded (key names only) and the provider, for the wiring check.</returns>
    public static KeyVaultLoadReport AddAiKeyVault(this IConfigurationManager configuration, IHostEnvironment environment) =>
        AddAiKeyVault(configuration, environment, new AzureKeyVaultConfigurationConnector(), AzureCredentialFactory.Create, TimeProvider.System);

    /// <summary>The testable core: connector, credential factory and clock are injected.</summary>
    internal static KeyVaultLoadReport AddAiKeyVault(
        IConfigurationManager configuration,
        IHostEnvironment environment,
        IKeyVaultConfigurationConnector connector,
        Func<IHostEnvironment, TokenCredential> credentialFactory,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(connector);
        ArgumentNullException.ThrowIfNull(credentialFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        // 1. The URI is checked before any credential is created or any network call is made.
        var vaultUri = KeyVaultUriValidator.Validate(configuration[KeyVaultUriValidator.ConfigurationKey]);

        // 2. Credential chain.
        var credential = credentialFactory(environment);

        // 3. The provider loads synchronously inside Add. Exactly one new provider must appear: it is "the vault".
        var root = configuration as IConfigurationRoot
            ?? throw new KeyVaultStartupException("The configuration of the host cannot be inspected; AddAiKeyVault needs the host configuration manager.");
        var providersBefore = root.Providers.ToList();
        try
        {
            connector.Add(configuration, vaultUri, credential, AiSecrets.ConfigurationKeys, timeProvider);
        }
        catch (Exception exception)
        {
            var mapped = KeyVaultErrorMapper.Map(exception, vaultUri.Host);
            if (mapped is null)
            {
                throw;
            }

            throw mapped;
        }

        var vaultProvider = FindAddedVaultProvider(root, providersBefore, connector);

        // 4. No other source may hold a secret key; the vault is identified by reference, not by type.
        SecretSourceGuard.EnsureVaultExclusive(root, AiSecrets.ConfigurationKeys, provider => ReferenceEquals(provider, vaultProvider));

        var loaded = vaultProvider is NamedSecretsConfigurationProvider named ? named.LoadedKeys : [];
        return new KeyVaultLoadReport(vaultUri.Host, loaded) { VaultProvider = vaultProvider };
    }

    /// <summary>Run after the host is built: the vault provider must still be the last configuration source, because a source added after it would outrank it.</summary>
    public static void EnsureVaultIsLastSource(IConfigurationRoot configuration, KeyVaultLoadReport report)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(report);

        var last = configuration.Providers.LastOrDefault();
        if (last is null || !ReferenceEquals(last, report.VaultProvider))
        {
            throw new KeyVaultStartupException(
                "A configuration source was added after Azure Key Vault and would outrank it. " +
                "AddAiKeyVault must be the last configuration source; add other sources before it.");
        }
    }

    private static IConfigurationProvider FindAddedVaultProvider(
        IConfigurationRoot configuration,
        IReadOnlyCollection<IConfigurationProvider> providersBefore,
        IKeyVaultConfigurationConnector connector)
    {
        var added = configuration.Providers.Where(provider => !providersBefore.Contains(provider)).ToList();
        if (added.Count != 1 || !connector.IsVaultProvider(added[0]))
        {
            throw new KeyVaultStartupException(
                $"Azure Key Vault must add exactly one configuration provider, but {added.Count} were added or the provider is not the vault provider. " +
                "This is a programming error in the vault set-up.");
        }

        return added[0];
    }
}
