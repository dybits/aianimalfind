using System.Diagnostics.CodeAnalysis;
using Azure.Core;
using Azure.Identity;

namespace Auth.Api.Hosting.KeyVault;

/// <summary>
/// Decides and builds the credential chain for Key Vault. The chain is stated explicitly instead of using the default
/// credential, because in Azure.Identity 1.21 the process variable <c>AZURE_TOKEN_CREDENTIALS</c> can re-enable credentials
/// that the options exclude (for example the environment client secret). A <see cref="ChainedTokenCredential"/> ignores
/// that variable.
/// </summary>
internal static class KeyVaultCredentialFactory
{
    /// <summary>
    /// The credentials of the chain, in order. Development: the CLI only. Any other environment: the CLI first (answers at
    /// once on a developer machine, no slow IMDS probe), then the system-assigned managed identity (no CLI exists in Azure).
    /// </summary>
    public static IReadOnlyList<KeyVaultCredentialKind> Plan(IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        return environment.IsDevelopment()
            ? [KeyVaultCredentialKind.AzureCli]
            : [KeyVaultCredentialKind.AzureCli, KeyVaultCredentialKind.ManagedIdentitySystemAssigned];
    }

    /// <summary>Builds exactly the <see cref="Plan"/>, nothing else.</summary>
    [ExcludeFromCodeCoverage(Justification = "Direct mapping of Plan to SDK credentials; verified by review and manual checks M4d, M4f.")]
    public static TokenCredential Create(IHostEnvironment environment) =>
        new ChainedTokenCredential([.. Plan(environment).Select(Build)]);

    [ExcludeFromCodeCoverage(Justification = "Constructs the SDK credentials; see Create.")]
    private static TokenCredential Build(KeyVaultCredentialKind kind) => kind switch
    {
        KeyVaultCredentialKind.AzureCli => new AzureCliCredential(),
        KeyVaultCredentialKind.ManagedIdentitySystemAssigned => new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown Key Vault credential kind."),
    };
}
