// Key Vault Secrets User on ONE secret (secret-scope RBAC) — INFRA-004 (FEAT-007 §8).
// The vault also holds Auth's JWT private key, so the AiAnalysis MI must not get a vault-wide role.
// The secret itself is NOT declared in Bicep: re-deploying a secret resource would overwrite the value the human set.
// It is created once as an empty/sentinel placeholder by the CLI step in the change request, BEFORE this deployment.

@description('Existing Key Vault name.')
param vaultName string

@description('Existing secret name.')
param secretName string

@description('Principal id that may read the secret.')
param principalId string

@description('Resource id of the resource that owns the identity (deterministic role assignment name; known before deployment).')
param principalResourceId string

@description('Role assignment description.')
param purpose string

// Built-in role: Key Vault Secrets User (read secret values).
var secretsUserRoleId = '4633458b-17de-408a-b874-0445c86b69e6'

resource vault 'Microsoft.KeyVault/vaults@2024-11-01' existing = {
  name: vaultName
}

resource secret 'Microsoft.KeyVault/vaults/secrets@2024-11-01' existing = {
  parent: vault
  name: secretName
}

resource secretsUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(secret.id, principalResourceId, secretsUserRoleId)
  scope: secret
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', secretsUserRoleId)
    principalId: principalId
    principalType: 'ServicePrincipal'
    description: purpose
  }
}
