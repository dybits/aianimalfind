// Function Code Deployer for the rollout identity (FEAT-023, ADR-0035), two assignments and nothing else:
//   1. the custom role "AIAnimalFind Function Code Deployer" at the scope of the AiAnalysis Function App (defined in pipeline-access.bicep, human-applied),
//   2. Storage Blob Data Reader at the scope of the single container deploymentpackage of the function's host storage account
//      (to read kudu-state and the active package; the host keys live in azure-webjobs-secrets, which stays out of reach).
// Nothing at resource-group or account scope, no write right on storage, no role-assignment rights.

@description('Name of the AiAnalysis Function App.')
param functionAppName string

@description('Name of the Function App host storage account.')
param hostStorageAccountName string

@description('Container the platform keeps the deployed packages in.')
param containerName string

@description('Principal (object) id of the rollout identity.')
param principalId string

@description('Resource id of the rollout identity (stable input for the assignment names).')
param principalResourceId string

@description('Full resource id of the custom role "AIAnimalFind Function Code Deployer".')
param roleDefinitionId string

// Built-in role, pinned by id (also in the allow-list and in the rollout list of pipeline-access.bicep).
var blobDataReaderRoleId = '2a2b9908-6ea1-4ae2-8e65-a410df84e7d1'

resource site 'Microsoft.Web/sites@2023-12-01' existing = {
  name: functionAppName
}

resource account 'Microsoft.Storage/storageAccounts@2023-05-01' existing = {
  name: hostStorageAccountName

  resource blobService 'blobServices' existing = {
    name: 'default'

    resource container 'containers' existing = {
      name: containerName
    }
  }
}

resource siteAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(site.id, principalResourceId, roleDefinitionId)
  scope: site
  properties: {
    roleDefinitionId: roleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
    description: 'Rollout identity deploys the code package of the AiAnalysis Function App and reads its state (FEAT-023).'
  }
}

resource containerAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(account::blobService::container.id, principalResourceId, blobDataReaderRoleId)
  scope: account::blobService::container
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataReaderRoleId)
    principalId: principalId
    principalType: 'ServicePrincipal'
    description: 'Rollout identity reads kudu-state and the active package in the container deploymentpackage only (FEAT-023).'
  }
}
