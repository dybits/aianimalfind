using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Tokens;

namespace Auth.Api.Hosting.KeyVault;

/// <summary>
/// The single list of configuration keys that Auth reads from Azure Key Vault and that no other configuration source may
/// hold (ADR-0008). A key is added here when a feature introduces a new secret.
/// </summary>
internal static class AuthSecrets
{
    /// <summary>The secret configuration keys (colon form). The vault secret name is derived by <c>KeyVaultSecretName</c>.</summary>
    public static IReadOnlyList<string> ConfigurationKeys { get; } =
    [
        JwtOptions.PrivateKeyPemKey,
        AuthDatabaseOptions.ConnectionStringKey,
    ];
}
