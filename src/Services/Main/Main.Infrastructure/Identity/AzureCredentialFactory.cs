using System.Diagnostics.CodeAnalysis;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Hosting;

namespace Main.Infrastructure.Identity;

/// <summary>The credentials Main may use to sign in to Azure services. Nothing else is ever used (ADR-0008, ADR-0012 section 5).</summary>
public enum AzureCredentialKind
{
    /// <summary>The Azure CLI credential: the developer's <c>az login</c>.</summary>
    AzureCli,

    /// <summary>The managed identity credential with the system-assigned identity (Azure hosting).</summary>
    ManagedIdentitySystemAssigned,
}

/// <summary>
/// Decides and builds the credential chain for Azure Storage (Entra, no key, no SAS). The chain is stated explicitly instead of
/// using the SDK's default credential, because in Azure.Identity 1.21 the process variable <c>AZURE_TOKEN_CREDENTIALS</c> can
/// re-enable credentials that the options exclude (for example the environment client secret). A <see cref="ChainedTokenCredential"/>
/// ignores that variable.
/// </summary>
public static class AzureCredentialFactory
{
    /// <summary>
    /// The credentials of the chain, in order. Development: the CLI only. Any other environment: the CLI first (answers at once on a
    /// developer machine, no slow metadata probe), then the system-assigned managed identity (no CLI exists in Azure).
    /// </summary>
    public static IReadOnlyList<AzureCredentialKind> Plan(IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        return environment.IsDevelopment()
            ? [AzureCredentialKind.AzureCli]
            : [AzureCredentialKind.AzureCli, AzureCredentialKind.ManagedIdentitySystemAssigned];
    }

    /// <summary>Builds exactly the <see cref="Plan"/>, nothing else.</summary>
    [ExcludeFromCodeCoverage(Justification = "Direct mapping of Plan to SDK credentials; verified by review and the manual session MA.")]
    public static TokenCredential Create(IHostEnvironment environment) =>
        new ChainedTokenCredential([.. Plan(environment).Select(Build)]);

    [ExcludeFromCodeCoverage(Justification = "Constructs the SDK credentials; see Create.")]
    private static TokenCredential Build(AzureCredentialKind kind) => kind switch
    {
        AzureCredentialKind.AzureCli => new AzureCliCredential(),
        AzureCredentialKind.ManagedIdentitySystemAssigned => new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown Azure credential kind."),
    };
}
