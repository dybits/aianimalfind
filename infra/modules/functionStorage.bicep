// Host storage account of the AiAnalysis Function App (Flex Consumption) — INFRA-004 (FEAT-007, ADR-0016).
// Kept apart from the photos account so the host's broad data roles (Blob Data Owner, Queue Data Contributor) never
// touch listing photos. Holds: host locks/keys (azure-webjobs-*), deployment package, marker blob.
// Cost: Standard_LRS Hot, no base fee — tiny blobs + host operations, cents per month.
// Access is Entra-only (shared key disabled); Flex uses identity-based AzureWebJobsStorage and deployment storage.
// Network: public endpoint, all networks (no VNet/private endpoint — cost policy); protection = Entra ID + RBAC.

@description('Azure region.')
param location string

@description('Storage account name (3-24 lowercase letters/digits, globally unique).')
@minLength(3)
@maxLength(24)
param accountName string

@description('Blob containers to create (all private).')
param containerNames array = [
  'deploymentpackage'
  'ai-control'
  // 'eventgrid-deadletter' removed in INFRA-006 (dead-letters live in stdlaianimalfinddevsdc since INFRA-005 rev 2)
]

@description('Object id of the developer Entra user (local `func start` uses this account as AzureWebJobsStorage).')
param developerPrincipalId string

@description('Tags.')
param tags object

// Built-in roles (Functions host storage, identity-based): Storage Blob Data Owner + Storage Queue Data Contributor.
var blobDataOwnerRoleId = 'b7e6dc6d-f1e8-4753-8033-0f276bb0955b'
var queueDataContributorRoleId = '974c5e8b-45b9-4653-ba55-5f855dd0fb88'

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
      defaultAction: 'Allow' // Flex without VNet integration needs the public endpoint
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
      enabled: false
    }
    containerDeleteRetentionPolicy: {
      enabled: false
    }
    isVersioningEnabled: false
    changeFeed: {
      enabled: false
    }
  }
}

resource containers 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = [
  for c in containerNames: {
    parent: blobService
    name: c
    properties: {
      publicAccess: 'None'
    }
  }
]

resource developerBlobOwner 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(account.id, developerPrincipalId, blobDataOwnerRoleId)
  scope: account
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataOwnerRoleId)
    principalId: developerPrincipalId
    principalType: 'User'
    description: 'Developer runs AiAnalysis locally (func start, AzureWebJobsStorage via az login) (INFRA-004).'
  }
}

resource developerQueueContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(account.id, developerPrincipalId, queueDataContributorRoleId)
  scope: account
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', queueDataContributorRoleId)
    principalId: developerPrincipalId
    principalType: 'User'
    description: 'Developer runs AiAnalysis locally (func start host queues) (INFRA-004).'
  }
}

output accountName string = account.name
output accountId string = account.id
output blobEndpoint string = account.properties.primaryEndpoints.blob
