namespace Auth.Infrastructure.Configuration;

/// <summary>
/// The one rule that maps a configuration key to its Azure Key Vault secret name (ADR-0007, ADR-0008):
/// the configuration separator <c>:</c> becomes <c>--</c> (Key Vault names allow only letters, digits and hyphens).
/// Used by the validators' messages, the secret allow-list and the source guard, so they can never disagree.
/// </summary>
public static class KeyVaultSecretName
{
    /// <summary>Returns the secret name of a configuration key, for example <c>Jwt:SigningKey:PrivateKeyPem</c> gives <c>Jwt--SigningKey--PrivateKeyPem</c>.</summary>
    /// <param name="configurationKey">The colon-separated configuration key.</param>
    public static string FromConfigurationKey(string configurationKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationKey);

        return configurationKey.Replace(":", "--", StringComparison.Ordinal);
    }
}
