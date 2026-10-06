using Auth.Infrastructure.Configuration;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Security.KeyVault.Secrets;

namespace Auth.Api.Hosting.KeyVault;

/// <summary>
/// Loads only the declared secrets, and only when they are usable: enabled and inside their validity window. A vault
/// secret can therefore never inject or override a non-secret configuration key (ADR-0008).
/// </summary>
internal sealed class AllowListSecretManager : KeyVaultSecretManager
{
    private readonly HashSet<string> _secretNames;
    private readonly TimeProvider _timeProvider;
    private readonly Lock _gate = new();
    private readonly List<string> _loadedKeys = [];

    /// <summary>Creates the manager.</summary>
    /// <param name="configurationKeys">The allowed configuration keys (colon form).</param>
    /// <param name="timeProvider">The clock used for the validity window.</param>
    public AllowListSecretManager(IEnumerable<string> configurationKeys, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(configurationKeys);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _secretNames = new HashSet<string>(
            configurationKeys.Select(KeyVaultSecretName.FromConfigurationKey),
            StringComparer.OrdinalIgnoreCase);
        _timeProvider = timeProvider;
    }

    /// <summary>The configuration keys that were actually loaded from the vault (names only), in load order.</summary>
    public IReadOnlyList<string> LoadedKeys
    {
        get
        {
            lock (_gate)
            {
                return [.. _loadedKeys];
            }
        }
    }

    /// <inheritdoc />
    public override bool Load(SecretProperties secret)
    {
        ArgumentNullException.ThrowIfNull(secret);

        if (!_secretNames.Contains(secret.Name) || secret.Enabled != true)
        {
            return false;
        }

        var now = _timeProvider.GetUtcNow();
        return (secret.NotBefore is null || secret.NotBefore <= now)
            && (secret.ExpiresOn is null || secret.ExpiresOn > now);
    }

    /// <inheritdoc />
    public override string GetKey(KeyVaultSecret secret)
    {
        var key = base.GetKey(secret);
        lock (_gate)
        {
            if (!_loadedKeys.Contains(key, StringComparer.Ordinal))
            {
                _loadedKeys.Add(key);
            }
        }

        return key;
    }
}
