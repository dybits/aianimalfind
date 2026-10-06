using Auth.Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Tokens;

/// <summary>
/// Fails application start when the JWT settings are missing or invalid. Failure messages name the configuration key
/// only, never a value (the signing key is a secret).
/// </summary>
public sealed class JwtOptionsValidator : IValidateOptions<JwtOptions>
{
    public ValidateOptionsResult Validate(string? name, JwtOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Issuer))
        {
            failures.Add("Missing required configuration 'Jwt:Issuer'.");
        }

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            failures.Add("Missing required configuration 'Jwt:Audience'.");
        }

        if (options.ClockSkew < TimeSpan.Zero || options.ClockSkew > JwtOptions.MaxClockSkew)
        {
            failures.Add("Configuration 'Jwt:ClockSkew' must be between 00:00:00 and 00:05:00.");
        }

        ValidatePrivateKey(options, failures);
        ValidateAdditionalKeys(options, failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidatePrivateKey(JwtOptions options, List<string> failures)
    {
        var pem = options.SigningKey?.PrivateKeyPem;
        if (string.IsNullOrWhiteSpace(pem))
        {
            failures.Add(
                $"Missing required configuration '{JwtOptions.PrivateKeyPemKey}'. " +
                $"Set it in Azure Key Vault as the secret '{KeyVaultSecretName.FromConfigurationKey(JwtOptions.PrivateKeyPemKey)}' " +
                "(enabled, not expired); see README \"JWT signing key\".");
            return;
        }

        using var rsa = SigningKeyPem.TryImportPrivateKey(pem, out var problem);
        if (rsa is null)
        {
            failures.Add($"Configuration '{JwtOptions.PrivateKeyPemKey}' {problem}.");
        }
    }

    private static void ValidateAdditionalKeys(JwtOptions options, List<string> failures)
    {
        foreach (var pem in options.AdditionalPublicKeysPem ?? [])
        {
            using var rsa = string.IsNullOrWhiteSpace(pem) ? null : SigningKeyPem.TryImportPublicKey(pem);
            if (rsa is null)
            {
                failures.Add(
                    $"Configuration '{JwtOptions.AdditionalPublicKeysKey}' must contain only RSA public keys (PUBLIC KEY or RSA PUBLIC KEY blocks) " +
                    $"of at least {SigningKeyPem.MinimumKeySizeInBits} bits (private keys are not accepted here).");
                return;
            }
        }
    }
}
