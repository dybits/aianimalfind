using Microsoft.Extensions.Configuration;

namespace AiAnalysis.Infrastructure.KeyVault;

/// <summary>What was loaded from the vault at start-up: the vault host and the configuration key names (never values).</summary>
/// <param name="VaultHost">The host name of the vault, for example <c>kv-example.vault.azure.net</c>.</param>
/// <param name="ConfigurationKeys">The configuration keys that were loaded from the vault.</param>
public sealed record KeyVaultLoadReport(string VaultHost, IReadOnlyList<string> ConfigurationKeys)
{
    /// <summary>
    /// The configuration provider that <c>connector.Add</c> created (identified by reference). Not part of the record's
    /// printed members, so it never reaches a log line.
    /// </summary>
    public IConfigurationProvider? VaultProvider { get; init; }
}
