// Web Data Protection key ring (INFRA-010 decision 4A, FEAT-018 P7, ADR-0028):
//   blob container `dataprotection` (private) in the existing photos account + RSA key `web-dataprotection` in the existing vault.
// Web MI: Storage Blob Data Contributor on the container only; Key Vault Crypto Service Encryption User on the key only
// (keys/read + wrap + unwrap). The key is a KEY, not a secret; nothing secret is declared or output here.
// Idempotent: the ARM keys PUT is "create if not exist" - a redeploy never rotates or replaces the key.
// Cost: a few blob/key operations per cold start (~$0.01/month).

@description('Existing photos storage account.')
param storageAccountName string

@description('Container name.')
param containerName string = 'dataprotection'

@description('Existing Key Vault.')
param vaultName string

@description('Key name.')
param keyName string = 'web-dataprotection'

@description('Principal id of the Web system-assigned identity.')
param webPrincipalId string

@description('Resource id of the Web Container App (deterministic role assignment names).')
param webResourceId string

param tags object

var blobDataContributorRoleId = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'
var cryptoServiceEncryptionUserRoleId = 'e147488a-f6f5-4113-8e2d-b22465e65bf6'

resource account 'Microsoft.Storage/storageAccounts@2023-05-01' existing = {
  name: storageAccountName
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' existing = {
  parent: account
  name: 'default'
}

resource container 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: containerName
  properties: {
    publicAccess: 'None'
  }
}

resource vault 'Microsoft.KeyVault/vaults@2024-11-01' existing = {
  name: vaultName
}

resource key 'Microsoft.KeyVault/vaults/keys@2024-11-01' = {
  parent: vault
  name: keyName
  tags: tags
  properties: {
    kty: 'RSA'
    keySize: 2048
    keyOps: [
      'wrapKey'
      'unwrapKey'
    ]
    attributes: {
      enabled: true
      exportable: false
    }
  }
}

resource webBlob 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(container.id, webResourceId, blobDataContributorRoleId)
  scope: container
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
    principalId: webPrincipalId
    principalType: 'ServicePrincipal'
    description: 'Web stores its Data Protection key ring (INFRA-010 4A). Container scope only.'
  }
}

resource webKey 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(key.id, webResourceId, cryptoServiceEncryptionUserRoleId)
  scope: key
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', cryptoServiceEncryptionUserRoleId)
    principalId: webPrincipalId
    principalType: 'ServicePrincipal'
    description: 'Web wraps/unwraps its key ring with web-dataprotection (INFRA-010 4A). Key scope only.'
  }
}

// Versionless key URI -> DataProtection:KeyUri (non-secret).
output keyUri string = '${vault.properties.vaultUri}keys/${key.name}'
output blobUri string = '${account.properties.primaryEndpoints.blob}${container.name}/web/keys.xml'
