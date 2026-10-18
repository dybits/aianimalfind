// Event Grid system topic on the photos/documents storage account — INFRA-004 phase 1 (FEAT-007, ADR-0016).
// The subscription to the Function's blobs_extension webhook is phase 2 (needs deployed function code).
// System-assigned identity: used in phase 2 for dead-lettering into the host account's `eventgrid-deadletter` container.
// Cost: $0 — the topic itself is free; first 100,000 operations/month free, then $0.06 per 100,000.

@description('Azure region (must equal the storage account region).')
param location string

@description('System topic name.')
param topicName string

@description('Name of the source storage account (photos + documents, same resource group).')
param sourceStorageAccountName string

@description('Name of the host storage account holding the dead-letter container.')
param deadLetterAccountName string

@description('Dead-letter container name.')
param deadLetterContainerName string = 'eventgrid-deadletter'

@description('Tags.')
param tags object

var blobDataContributorRoleId = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'

resource source 'Microsoft.Storage/storageAccounts@2023-05-01' existing = {
  name: sourceStorageAccountName
}

resource topic 'Microsoft.EventGrid/systemTopics@2025-02-15' = {
  name: topicName
  location: location
  tags: tags
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    source: source.id
    topicType: 'Microsoft.Storage.StorageAccounts'
  }
}

resource deadLetterAccount 'Microsoft.Storage/storageAccounts@2023-05-01' existing = {
  name: deadLetterAccountName
}

resource deadLetterBlobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' existing = {
  parent: deadLetterAccount
  name: 'default'
}

resource deadLetterContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' existing = {
  parent: deadLetterBlobService
  name: deadLetterContainerName
}

resource deadLetterWriter 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(deadLetterContainer.id, topic.id, blobDataContributorRoleId)
  scope: deadLetterContainer
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
    principalId: topic.identity.principalId
    principalType: 'ServicePrincipal'
    description: 'Event Grid dead-letter writes (INFRA-004). Container scope.'
  }
}

output topicName string = topic.name
output topicId string = topic.id
