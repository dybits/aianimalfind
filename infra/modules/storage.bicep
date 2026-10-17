// Storage account for listing photos (FEAT-005, ADR-0013) + private container + developer data role.
// Cost: Standard_LRS Hot, pay per GB stored ($0.0184/GB/month swedencentral) + operations; no base fee.
// Access is Entra-only: shared key disabled, no anonymous/public blob access, no SAS (account keys unusable).
// Network (human decision FEAT-005 Gate 2 Q3 (b), 2026-10-13, accepted risk in INFRA-003): public endpoint reachable
// from ALL networks (defaultAction Allow) — protection is Entra ID + RBAC only.
// Deliberately off (cost / "deleted photos must really go"): blob + container soft delete, versioning, change feed,
// last-access tracking, lifecycle rules, diagnostic settings.

@description('Azure region.')
param location string

@description('Storage account name (3-24 lowercase letters/digits, globally unique).')
@minLength(3)
@maxLength(24)
param accountName string

@description('Private blob container for listing photos.')
param photosContainerName string = 'photos'

@description('Object id of the developer Entra user who gets Storage Blob Data Contributor on the photos container.')
param developerPrincipalId string

@description('Tags.')
param tags object

// Built-in role: Storage Blob Data Contributor (read/write/delete blobs; no account keys, no RBAC management).
var blobDataContributorRoleId = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'

resource account 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: accountName
  location: location
  tags: tags
  kind: 'StorageV2'
  sku: {
    name: 'Standard_LRS'
  }
  properties: {
    accessTier: 'Hot'
    supportsHttpsTrafficOnly: true
    minimumTlsVersion: 'TLS1_2'
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
    defaultToOAuthAuthentication: true
    allowCrossTenantReplication: false
    isHnsEnabled: false
    isSftpEnabled: false
    isLocalUserEnabled: false
    dnsEndpointType: 'Standard'
    publicNetworkAccess: 'Enabled'
    networkAcls: {
      defaultAction: 'Allow' // human decision Gate 2 Q3 (b): all networks
      bypass: 'None'
      ipRules: []
      virtualNetworkRules: []
    }
    encryption: {
      keySource: 'Microsoft.Storage'
      services: {
        blob: {
          enabled: true
          keyType: 'Account'
        }
      }
    }
  }
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: account
  name: 'default'
  properties: {
    deleteRetentionPolicy: {
      enabled: false // deleted photos must really go (GDPR, cost)
    }
    containerDeleteRetentionPolicy: {
      enabled: false
    }
    isVersioningEnabled: false
    changeFeed: {
      enabled: false
    }
    lastAccessTimeTrackingPolicy: {
      enable: false
    }
  }
}

resource photos 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: photosContainerName
  properties: {
    publicAccess: 'None'
  }
}

resource developerBlobContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(photos.id, developerPrincipalId, blobDataContributorRoleId)
  scope: photos
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
    principalId: developerPrincipalId
    principalType: 'User'
    description: 'Developer runs Main locally via az login (INFRA-003, ADR-0013). Container scope only.'
  }
}

output accountName string = account.name
output blobEndpoint string = account.properties.primaryEndpoints.blob
output photosContainerName string = photos.name
