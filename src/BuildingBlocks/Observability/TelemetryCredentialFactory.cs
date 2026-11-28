using Azure.Core;
using Azure.Identity;

namespace AIAnimalFind.Observability;

/// <summary>
/// The credential the Azure Monitor exporters use to get an Entra token (the component accepts no key, ADR-0008): the signed-in Azure CLI
/// user in Development, the system-assigned managed identity of the app everywhere else. Never <c>DefaultAzureCredential</c>.
/// </summary>
internal static class TelemetryCredentialFactory
{
    /// <summary>Creates the credential. No token is requested here.</summary>
    /// <param name="isDevelopment">True in the Development environment.</param>
    /// <returns>The credential.</returns>
    public static TokenCredential Create(bool isDevelopment) =>
        isDevelopment
            ? new AzureCliCredential()
            : new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned);
}
