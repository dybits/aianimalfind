using System.Diagnostics.CodeAnalysis;
using Azure.Core;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Security.KeyVault.Secrets;

namespace Auth.Api.Hosting.KeyVault;

/// <summary>The real connector: the only class that creates a <see cref="SecretClient"/> and contacts Azure.</summary>
[ExcludeFromCodeCoverage(Justification = "Only class that contacts Azure; verified by manual checks M19 and M4.")]
internal sealed class AzureKeyVaultConfigurationConnector : IKeyVaultConfigurationConnector
{
    public void Add(IConfigurationBuilder builder, Uri vaultUri, TokenCredential credential, KeyVaultSecretManager manager)
    {
        var client = new SecretClient(vaultUri, credential, KeyVaultClientOptionsFactory.Create());
        builder.AddAzureKeyVault(client, KeyVaultClientOptionsFactory.CreateProviderOptions(manager));
    }

    public bool IsVaultProvider(IConfigurationProvider provider) => provider is AzureKeyVaultConfigurationProvider;
}
