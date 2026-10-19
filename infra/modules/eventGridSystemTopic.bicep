// Event Grid system topic on the photos/documents storage account — INFRA-004 phase 1 (FEAT-007, ADR-0016).
// The subscription to the Function's blobs_extension webhook is INFRA-005 (eventGridBlobTriggerSubscription.bicep).
// System-assigned identity: dead-letters into the dedicated account stdlaianimalfinddevsdc (role in deadLetterStorage.bicep).
// INFRA-006: the former container-scope role on stfnaianimalfinddevsdc/eventgrid-deadletter was removed (CLI delete step).
// Cost: $0 — the topic itself is free; first 100,000 operations/month free, then $0.06 per 100,000.

@description('Azure region (must equal the storage account region).')
param location string

@description('System topic name.')
param topicName string

@description('Name of the source storage account (photos + documents, same resource group).')
param sourceStorageAccountName string

@description('Tags.')
param tags object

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

output topicName string = topic.name
output topicId string = topic.id
