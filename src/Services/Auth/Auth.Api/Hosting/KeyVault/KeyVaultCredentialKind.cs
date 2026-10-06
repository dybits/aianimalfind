namespace Auth.Api.Hosting.KeyVault;

/// <summary>The credentials the Key Vault chain may contain. Nothing else is ever used for the vault (ADR-0008).</summary>
internal enum KeyVaultCredentialKind
{
    /// <summary>The Azure CLI credential: the developer's <c>az login</c>.</summary>
    AzureCli,

    /// <summary>The managed identity credential with the system-assigned identity (Azure hosting).</summary>
    ManagedIdentitySystemAssigned,
}
