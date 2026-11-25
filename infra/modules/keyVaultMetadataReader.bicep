// Key Vault Reader at vault scope (INFRA-010): lets Auth's Key Vault configuration provider LIST secret names
// (secrets/readMetadata) without reading any secret value. Values are readable only for the secrets that get their own
// secret-scope Key Vault Secrets User assignment (keyVaultSecretReader.bicep), so the Auth identity cannot read
// e.g. Anthropic--ApiKey. Narrower than the skill baseline "Secrets User on the vault".

param vaultName string
param principalId string

@description('Resource id of the resource that owns the identity (deterministic role assignment name).')
param principalResourceId string

param purpose string

// Built-in role: Key Vault Reader (metadata only, no secret/key/certificate values).
var keyVaultReaderRoleId = '21090545-7ca7-4776-b22c-e363652d74d2'

resource vault 'Microsoft.KeyVault/vaults@2024-11-01' existing = {
  name: vaultName
}

resource reader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, principalResourceId, keyVaultReaderRoleId)
  scope: vault
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', keyVaultReaderRoleId)
    principalId: principalId
    principalType: 'ServicePrincipal'
    description: purpose
  }
}
