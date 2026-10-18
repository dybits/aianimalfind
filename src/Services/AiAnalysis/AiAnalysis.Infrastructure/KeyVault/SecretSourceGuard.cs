using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.CommandLine;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Configuration.Memory;

namespace AiAnalysis.Infrastructure.KeyVault;

/// <summary>
/// Makes the vault the only source of the secret keys (ADR-0008): a secret that is also set by an environment variable,
/// the command line or a file would silently shadow or be shadowed by the vault value, so start-up fails instead.
/// Only the key, the secret name and the kind of source are reported - never a value.
/// </summary>
internal static class SecretSourceGuard
{
    /// <summary>Throws when any non-vault provider holds one of the secret keys (even with an empty value).</summary>
    /// <param name="configuration">The built configuration; its providers are inspected, no value is read out.</param>
    /// <param name="secretKeys">The configuration keys that may only come from the vault.</param>
    /// <param name="isVaultProvider">Tells whether a provider is the Key Vault provider.</param>
    public static void EnsureVaultExclusive(
        IConfigurationRoot configuration,
        IReadOnlyList<string> secretKeys,
        Func<IConfigurationProvider, bool> isVaultProvider)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(secretKeys);
        ArgumentNullException.ThrowIfNull(isVaultProvider);

        var providers = configuration.Providers.Where(provider => !isVaultProvider(provider)).ToList();

        foreach (var key in secretKeys)
        {
            foreach (var provider in providers)
            {
                if (provider.TryGet(key, out _))
                {
                    throw new KeyVaultStartupException(
                        $"Configuration '{key}' must come only from Azure Key Vault (secret '{KeyVaultSecretName.FromConfigurationKey(key)}'), " +
                        $"but it is also set by {Describe(provider)}. Remove it there.");
                }
            }
        }
    }

    private static string Describe(IConfigurationProvider provider) => provider switch
    {
        EnvironmentVariablesConfigurationProvider => "environment variables",
        CommandLineConfigurationProvider => "the command line",
        JsonConfigurationProvider json => json.Source.Path is { Length: > 0 } path
            ? $"JSON file '{Path.GetFileName(path)}'"
            : "a JSON file",
        MemoryConfigurationProvider => "in-memory configuration",
        _ => $"configuration provider '{provider.GetType().Name}'",
    };
}
