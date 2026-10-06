using Azure.Core;
using Azure.Extensions.AspNetCore.Configuration.Secrets;

namespace Auth.Api.Hosting.KeyVault;

/// <summary>
/// The seam to the vault: the only place that talks to Azure. Unit tests replace it with a mock, so no test builds a real
/// client or credential.
/// </summary>
internal interface IKeyVaultConfigurationConnector
{
    /// <summary>Adds the Key Vault configuration provider (loads synchronously, once) to the builder.</summary>
    void Add(IConfigurationBuilder builder, Uri vaultUri, TokenCredential credential, KeyVaultSecretManager manager);

    /// <summary>Tells whether a configuration provider is the Key Vault provider added by <see cref="Add"/>.</summary>
    bool IsVaultProvider(IConfigurationProvider provider);
}
