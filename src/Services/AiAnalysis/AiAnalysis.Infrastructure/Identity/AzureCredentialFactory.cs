using System.Diagnostics.CodeAnalysis;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Hosting;

namespace AiAnalysis.Infrastructure.Identity;

/// <summary>The credentials the AI service may use to sign in to Azure services from application code. Nothing else is ever used (ADR-0008).</summary>
public enum AzureCredentialKind
{
    /// <summary>The Azure CLI credential: the developer's <c>az login</c>.</summary>
    AzureCli,

    /// <summary>The managed identity credential with the system-assigned identity (Azure hosting).</summary>
    ManagedIdentitySystemAssigned,
}

/// <summary>
/// Decides and builds the one credential chain for Key Vault, Blob Storage and Azure OpenAI (ADR-0008): <c>AzureCliCredential</c> in
/// Development, plus the system-assigned <c>ManagedIdentityCredential</c> elsewhere - never the default credential, because the process
/// variable <c>AZURE_TOKEN_CREDENTIALS</c> can re-enable credentials that the options exclude. The Functions host signs in its own bindings
/// itself (accepted deviation, 02-architecture 2.1).
/// </summary>
public static class AzureCredentialFactory
{
    /// <summary>The credentials of the chain, in order.</summary>
    public static IReadOnlyList<AzureCredentialKind> Plan(IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        return environment.IsDevelopment()
            ? [AzureCredentialKind.AzureCli]
            : [AzureCredentialKind.AzureCli, AzureCredentialKind.ManagedIdentitySystemAssigned];
    }

    /// <summary>Builds exactly the <see cref="Plan"/>, nothing else.</summary>
    [ExcludeFromCodeCoverage(Justification = "Direct mapping of Plan to SDK credentials; verified by review and the live session.")]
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
