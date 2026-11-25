// Data roles of the hosted Main identity on the EXISTING photos account (INFRA-010). Container scope only, never account scope.
//   photos        : Storage Blob Data Contributor (upload, delete, read photos)
//   listing-state : Storage Blob Data Contributor (writes ListingStateV1 documents for AiAnalysis)
//   ai-results    : Storage Blob Data Reader      (reads match/flag documents written by AiAnalysis)

param storageAccountName string
param photosContainerName string = 'photos'
param listingStateContainerName string = 'listing-state'
param aiResultsContainerName string = 'ai-results'

@description('Principal id of the Main system-assigned identity.')
param mainPrincipalId string

@description('Resource id of the Main Container App (deterministic role assignment names).')
param mainResourceId string

var blobDataContributorRoleId = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'
var blobDataReaderRoleId = '2a2b9908-6ea1-4ae2-8e65-a410df84e7d1'

resource account 'Microsoft.Storage/storageAccounts@2023-05-01' existing = {
  name: storageAccountName
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' existing = {
  parent: account
  name: 'default'
}

resource photos 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' existing = {
  parent: blobService
  name: photosContainerName
}

resource listingState 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' existing = {
  parent: blobService
  name: listingStateContainerName
}

resource aiResults 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' existing = {
  parent: blobService
  name: aiResultsContainerName
}

resource photosContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(photos.id, mainResourceId, blobDataContributorRoleId)
  scope: photos
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
    principalId: mainPrincipalId
    principalType: 'ServicePrincipal'
    description: 'Hosted Main stores listing photos (INFRA-010). Container scope.'
  }
}

resource listingStateContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(listingState.id, mainResourceId, blobDataContributorRoleId)
  scope: listingState
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
    principalId: mainPrincipalId
    principalType: 'ServicePrincipal'
    description: 'Hosted Main writes listing state documents (INFRA-010). Container scope.'
  }
}

resource aiResultsReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(aiResults.id, mainResourceId, blobDataReaderRoleId)
  scope: aiResults
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataReaderRoleId)
    principalId: mainPrincipalId
    principalType: 'ServicePrincipal'
    description: 'Hosted Main reads AI result documents (INFRA-010). Container scope, read only.'
  }
}
