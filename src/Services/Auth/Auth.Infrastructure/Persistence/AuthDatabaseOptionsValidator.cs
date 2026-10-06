using Auth.Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Persistence;

/// <summary>
/// Fails application start when the Auth database connection string is missing.
/// The failure message names the configuration key only, never a value.
/// </summary>
public sealed class AuthDatabaseOptionsValidator : IValidateOptions<AuthDatabaseOptions>
{
    private static readonly string _missingMessage =
        $"Missing required configuration '{AuthDatabaseOptions.ConnectionStringKey}'. " +
        $"Set it in Azure Key Vault as the secret '{KeyVaultSecretName.FromConfigurationKey(AuthDatabaseOptions.ConnectionStringKey)}' " +
        "(enabled, not expired); see README \"Configuration\".";

    public ValidateOptionsResult Validate(string? name, AuthDatabaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return string.IsNullOrWhiteSpace(options.ConnectionString)
            ? ValidateOptionsResult.Fail(_missingMessage)
            : ValidateOptionsResult.Success;
    }
}
