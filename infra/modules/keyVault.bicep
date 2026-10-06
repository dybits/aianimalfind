// Azure Key Vault — the ONLY store for secrets of the environment (CLAUDE.md, ADR-0007).
// Standard SKU (no base fee, $0.03 per 10,000 operations), RBAC authorization (no access policies),
// soft delete + purge protection (IRREVERSIBLE — human choice INFRA-002 B2), audit to Log Analytics.
// Network (human choice INFRA-002 C1, accepted risk): public network access from ALL networks —
// protection is Entra ID + RBAC only. No secret values are ever declared here; the human sets them.

@description('Azure region.')
param location string

@description('Vault name (3-24 chars, globally unique).')
@minLength(3)
@maxLength(24)
param vaultName string

@description('Entra tenant id.')
param tenantId string

@description('Soft-delete retention in days (7-90). Immutable after creation.')
@minValue(7)
@maxValue(90)
param softDeleteRetentionInDays int = 7

@description('Object id of the developer Entra user who sets/rotates secret values (Key Vault Secrets Officer at vault scope).')
param developerPrincipalId string

@description('Resource id of the Log Analytics workspace that receives the AuditEvent log.')
param logAnalyticsWorkspaceId string

@description('Tags.')
param tags object

// Built-in role: Key Vault Secrets Officer (data actions Microsoft.KeyVault/vaults/secrets/*).
var secretsOfficerRoleId = 'b86a8fe4-44ce-4948-aee5-eccb2c155cd7'

resource vault 'Microsoft.KeyVault/vaults@2024-11-01' = {
  name: vaultName
  location: location
  tags: tags
  properties: {
    tenantId: tenantId
    sku: {
      family: 'A'
      name: 'standard'
    }
    enableRbacAuthorization: true
    accessPolicies: []
    enableSoftDelete: true
    softDeleteRetentionInDays: softDeleteRetentionInDays
    enablePurgeProtection: true
    enabledForDeployment: false
    enabledForTemplateDeployment: false
    enabledForDiskEncryption: false
    publicNetworkAccess: 'Enabled'
    networkAcls: {
      defaultAction: 'Allow'
      bypass: 'None'
      ipRules: []
      virtualNetworkRules: []
    }
  }
}

resource secretsOfficer 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, developerPrincipalId, secretsOfficerRoleId)
  scope: vault
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', secretsOfficerRoleId)
    principalId: developerPrincipalId
    principalType: 'User'
    description: 'Developer sets/rotates secret values (INFRA-002, ADR-0007).'
  }
}

resource audit 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'diag-${vaultName}'
  scope: vault
  properties: {
    workspaceId: logAnalyticsWorkspaceId
    logs: [
      {
        category: 'AuditEvent'
        enabled: true
      }
    ]
  }
}

output vaultName string = vault.name
output vaultUri string = vault.properties.vaultUri
output vaultId string = vault.id
