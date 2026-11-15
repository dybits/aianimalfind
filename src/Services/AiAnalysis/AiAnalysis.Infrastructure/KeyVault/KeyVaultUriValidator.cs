namespace AiAnalysis.Infrastructure.KeyVault;

/// <summary>
/// Validates <c>KeyVault:Uri</c> before anything contacts Azure. The value is never echoed in a message: it can come from
/// an environment variable or a command line and is not trusted.
/// </summary>
internal static class KeyVaultUriValidator
{
    /// <summary>The configuration key of the vault URI (not a secret).</summary>
    public const string ConfigurationKey = "KeyVault:Uri";

    private const string VaultHostSuffix = ".vault.azure.net";

    internal const string MissingMessage =
        "Missing required configuration '" + ConfigurationKey + "'. " +
        "Set it to the vault URI (https://<name>.vault.azure.net/) in appsettings.<Environment>.json or the environment variable KeyVault__Uri.";

    internal const string InvalidMessage =
        "Configuration '" + ConfigurationKey + "' must be the https URI of an Azure Key Vault (https://<name>.vault.azure.net/).";

    /// <summary>Returns the vault URI, or throws a <see cref="KeyVaultStartupException"/> that names the key only.</summary>
    /// <param name="value">The configured value.</param>
    public static Uri Validate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new KeyVaultStartupException(MissingMessage);
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || uri.UserInfo.Length > 0
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0
            || uri.AbsolutePath != "/"
            || !uri.Host.EndsWith(VaultHostSuffix, StringComparison.OrdinalIgnoreCase)
            || uri.Host.Length == VaultHostSuffix.Length)
        {
            throw new KeyVaultStartupException(InvalidMessage);
        }

        return uri;
    }
}
