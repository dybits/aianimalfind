// Dedicated Event Grid dead-letter storage account — INFRA-005 rev 2 (FEAT-007, human choice option A, 2026-10-19).
// Why a separate account: Event Grid validates the dead-letter identity's role at STORAGE ACCOUNT scope; a dedicated
// account that holds nothing but dead-lettered events keeps the topic identity least-privileged (rev 1 failed with
// container scope on the host account).
// Cost: Standard_LRS Hot, no base fee; holds only events undeliverable for 24 h (KBs) — ≈ $0.
// Access: Entra-only (shared key off, no anonymous access); public endpoint (Event Grid + Flex without VNet).

@description('Azure region.')
param location string

@description('Storage account name (3-24 lowercase letters/digits, globally unique).')
@minLength(3)
@maxLength(24)
param accountName string

@description('Dead-letter container.')
param containerName string = 'eventgrid-deadletter'

@description('Existing Event Grid system topic whose system-assigned identity dead-letters into this account.')
param systemTopicName string

@description('Principal id of the AiAnalysis Function MI (reads and deletes dead-lettered events in the daily replay).')
param functionPrincipalId string

@description('Resource id of the Function App (deterministic role assignment names).')
param functionResourceId string

@description('Object id of the developer Entra user (local daily run reads dead-letters).')
param developerPrincipalId string

@description('Tags.')
param tags object

var blobDataContributorRoleId = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'
var blobDataReaderRoleId = '2a2b9908-6ea1-4ae2-8e65-a410df84e7d1'

resource topic 'Microsoft.EventGrid/systemTopics@2025-02-15' existing = {
  name: systemTopicName
}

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
      defaultAction: 'Allow'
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

resource container 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: containerName
  properties: {
    publicAccess: 'None'
  }
}

// Account scope is required by Event Grid's dead-letter validation; the account holds nothing else.
resource topicWriter 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(account.id, topic.id, blobDataContributorRoleId)
  scope: account
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
    principalId: topic.identity.principalId
    principalType: 'ServicePrincipal'
    description: 'Event Grid system topic dead-letters undeliverable listing-state events (INFRA-005 rev 2). Dead-letter-only account.'
  }
}

// INFRA-006 (human choice 1a): the daily replay deletes each replayed dead-letter blob -> Contributor, but only on the
// dead-letter CONTAINER (Event Grid needs account scope for its own identity; the Function does not).
// The former account-scope Reader (INFRA-005) is removed by the CLI step in INFRA-006 (incremental deploys never delete).
resource functionContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(container.id, functionResourceId, blobDataContributorRoleId)
  scope: container
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
    principalId: functionPrincipalId
    principalType: 'ServicePrincipal'
    description: 'AiAnalysis daily run reads and deletes replayed dead-letter blobs (INFRA-006). Container scope.'
  }
}

resource developerReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(account.id, developerPrincipalId, blobDataReaderRoleId)
  scope: account
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataReaderRoleId)
    principalId: developerPrincipalId
    principalType: 'User'
    description: 'Local AiAnalysis daily run reads dead-lettered events (INFRA-005 rev 2). Read only.'
  }
}

output accountName string = account.name
output containerName string = container.name
