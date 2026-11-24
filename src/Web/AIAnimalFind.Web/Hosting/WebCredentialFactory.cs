using System.Diagnostics.CodeAnalysis;
using Azure.Core;
using Azure.Identity;

namespace AIAnimalFind.Web.Hosting;

/// <summary>The credentials Web may use for its Azure data-plane calls (the Data Protection ring). Nothing else is ever used (ADR-0008).</summary>
internal enum WebCredentialKind
{
    /// <summary>The Azure CLI credential: the developer's <c>az login</c>.</summary>
    AzureCli,

    /// <summary>The managed identity credential with the system-assigned identity (Azure hosting).</summary>
    ManagedIdentitySystemAssigned,
}

/// <summary>
/// Decides and builds the credential chain of Web (FEAT-018, ADR-0008, ADR-0028): the same plan as Auth's Key Vault chain, stated explicitly instead
/// of the default credential because the process variable <c>AZURE_TOKEN_CREDENTIALS</c> can re-enable credentials that are not wanted. A
/// <see cref="ChainedTokenCredential"/> ignores that variable. Web has no secret and no key of its own: the managed identity is the credential.
/// </summary>
internal static class WebCredentialFactory
{
    /// <summary>
    /// The credentials of the chain, in order. Development: the CLI only. Any other environment: the CLI first (answers at once on a developer
    /// machine, no slow IMDS probe), then the system-assigned managed identity (no CLI exists in Azure).
    /// </summary>
    public static IReadOnlyList<WebCredentialKind> Plan(IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        return Plan(environment.IsDevelopment());
    }

    /// <summary>The same plan from a flag, for a caller that has no environment object (a bare service collection counts as hosted).</summary>
    internal static IReadOnlyList<WebCredentialKind> Plan(bool development) =>
        development
            ? [WebCredentialKind.AzureCli]
            : [WebCredentialKind.AzureCli, WebCredentialKind.ManagedIdentitySystemAssigned];

    /// <summary>Builds exactly the <see cref="Plan(bool)"/>, nothing else.</summary>
    [ExcludeFromCodeCoverage(Justification = "Direct mapping of Plan to SDK credentials; verified by review and manual check M3.")]
    public static TokenCredential Create(bool development) =>
        new ChainedTokenCredential([.. Plan(development).Select(Build)]);

    [ExcludeFromCodeCoverage(Justification = "Constructs the SDK credentials; see Create.")]
    private static TokenCredential Build(WebCredentialKind kind) => kind switch
    {
        WebCredentialKind.AzureCli => new AzureCliCredential(),
        WebCredentialKind.ManagedIdentitySystemAssigned => new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown Web credential kind."),
    };
}
