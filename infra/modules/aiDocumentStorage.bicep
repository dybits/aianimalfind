// AI document containers + data roles on the EXISTING photos storage account (INFRA-003) — INFRA-004 (FEAT-007, ADR-0016).
//   listing-state : Main writes ListingStateV1 documents; AiAnalysis reads (trigger) and deletes erasure tombstones (INFRA-018, no write).
//   ai-results    : AiAnalysis writes matches/ + flags/ documents; Main (developer identity) reads.
//   queue webjobs-blobtrigger-poison : poison queue of the Blob trigger (the trigger writes it in the trigger's own account).
// Least privilege: every role is scoped to ONE container / ONE queue, never to the account.
// Cost: containers/queue have no base fee; documents are a few KB.

@description('Name of the existing photos storage account.')
param accountName string

@description('Existing photos container (AiAnalysis reads photos).')
param photosContainerName string = 'photos'

@description('Listing state documents container.')
param listingStateContainerName string = 'listing-state'

@description('AI result documents container.')
param aiResultsContainerName string = 'ai-results'

@description('Poison queue of the Blob trigger (fixed name used by the Functions runtime).')
param poisonQueueName string = 'webjobs-blobtrigger-poison'

@description('Principal id of the AiAnalysis Function App managed identity.')
param functionPrincipalId string

@description('Resource id of the Function App (deterministic role assignment names; known before deployment).')
param functionResourceId string

@description('Object id of the developer Entra user (runs Main and AiAnalysis locally).')
param developerPrincipalId string

// Built-in roles
var blobDataReaderRoleId = '2a2b9908-6ea1-4ae2-8e65-a410df84e7d1'
var blobDataContributorRoleId = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'
var queueDataContributorRoleId = '974c5e8b-45b9-4653-ba55-5f855dd0fb88'

resource account 'Microsoft.Storage/storageAccounts@2023-05-01' existing = {
  name: accountName
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' existing = {
  parent: account
  name: 'default'
}

resource photos 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' existing = {
  parent: blobService
  name: photosContainerName
}

resource listingState 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: listingStateContainerName
  properties: {
    publicAccess: 'None'
  }
}

resource aiResults 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: aiResultsContainerName
  properties: {
    publicAccess: 'None'
  }
}

// The queue service always exists; referenced (not re-PUT) so its settings stay untouched.
resource queueService 'Microsoft.Storage/storageAccounts/queueServices@2023-05-01' existing = {
  parent: account
  name: 'default'
}

resource poisonQueue 'Microsoft.Storage/storageAccounts/queueServices/queues@2023-05-01' = {
  parent: queueService
  name: poisonQueueName
  properties: {}
}

// ---- AiAnalysis Function MI ----
resource fnPhotosReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(photos.id, functionResourceId, blobDataReaderRoleId)
  scope: photos
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataReaderRoleId)
    principalId: functionPrincipalId
    principalType: 'ServicePrincipal'
    description: 'AiAnalysis reads listing photos (INFRA-004). Container scope, read only.'
  }
}

resource fnListingStateReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(listingState.id, functionResourceId, blobDataReaderRoleId)
  scope: listingState
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataReaderRoleId)
    principalId: functionPrincipalId
    principalType: 'ServicePrincipal'
    description: 'AiAnalysis Blob trigger (Event Grid source) reads listing state documents (INFRA-004). Read only.'
  }
}

// FEAT-026 / INFRA-018 (ADR-0038): AiAnalysis deletes processed erasure tombstones in listing-state. Storage Blob Data
// Contributor at container scope with an ABAC condition that denies every blob write action (write, add, move), so the only
// capability added to the Reader assignment above is blob DELETE; Main stays the only writer (ADR-0016). The Reader assignment
// is kept on purpose: incremental deployments never remove it, rollback = drop this one resource.
// The condition's expression is always false at this scope (the container IS listing-state), i.e. write/add/move are never allowed.
// Not coverable by ABAC (control-plane "actions" of the role, accepted risk in INFRA-018): containers/delete|write|read and
// generateUserDelegationKey/action — same as the existing ai-results Contributor assignment.
var listingStateDeleteOnlyCondition = '((!(ActionMatches{\'Microsoft.Storage/storageAccounts/blobServices/containers/blobs/write\'}) AND !(ActionMatches{\'Microsoft.Storage/storageAccounts/blobServices/containers/blobs/add/action\'}) AND !(ActionMatches{\'Microsoft.Storage/storageAccounts/blobServices/containers/blobs/move/action\'})) OR (@Resource[Microsoft.Storage/storageAccounts/blobServices/containers:name] StringNotEquals \'${listingStateContainerName}\'))'

resource fnListingStateDeleter 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(listingState.id, functionResourceId, blobDataContributorRoleId)
  scope: listingState
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
    principalId: functionPrincipalId
    principalType: 'ServicePrincipal'
    description: 'AiAnalysis deletes processed erasure tombstones (INFRA-018, FEAT-026). ABAC: blob write/add/move denied, read + delete only.'
    condition: listingStateDeleteOnlyCondition
    conditionVersion: '2.0'
  }
}

resource fnAiResultsContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(aiResults.id, functionResourceId, blobDataContributorRoleId)
  scope: aiResults
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
    principalId: functionPrincipalId
    principalType: 'ServicePrincipal'
    description: 'AiAnalysis writes match/flag result documents (INFRA-004). Container scope.'
  }
}

resource fnPoisonQueueContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(poisonQueue.id, functionResourceId, queueDataContributorRoleId)
  scope: poisonQueue
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', queueDataContributorRoleId)
    principalId: functionPrincipalId
    principalType: 'ServicePrincipal'
    description: 'Blob trigger poison messages (INFRA-004). Scoped to the one poison queue.'
  }
}

// ---- Developer (Main + AiAnalysis run locally with az login; Main has no Azure identity yet) ----
resource devListingStateContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(listingState.id, developerPrincipalId, blobDataContributorRoleId)
  scope: listingState
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
    principalId: developerPrincipalId
    principalType: 'User'
    description: 'Local Main writes listing state documents (INFRA-004). Container scope.'
  }
}

resource devAiResultsContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(aiResults.id, developerPrincipalId, blobDataContributorRoleId)
  scope: aiResults
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
    principalId: developerPrincipalId
    principalType: 'User'
    description: 'Local Main reads / local AiAnalysis writes result documents (INFRA-004). Container scope.'
  }
}

resource devPoisonQueueContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(poisonQueue.id, developerPrincipalId, queueDataContributorRoleId)
  scope: poisonQueue
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', queueDataContributorRoleId)
    principalId: developerPrincipalId
    principalType: 'User'
    description: 'Local AiAnalysis Blob trigger poison queue (INFRA-004). Queue scope.'
  }
}

output listingStateContainerName string = listingState.name
output aiResultsContainerName string = aiResults.name
output queueEndpoint string = account.properties.primaryEndpoints.queue
