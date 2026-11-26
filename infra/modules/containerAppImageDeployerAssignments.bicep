// Image Deployer role for the rollout identity (FEAT-020, ADR-0033), scoped to exactly the four container apps and the
// Container Apps environment (join). Nothing at resource-group scope, no role-assignment rights.

@description('Container App names (auth, main, gateway, web).')
param appNames array

@description('Container Apps environment name.')
param environmentName string

@description('Principal (object) id of the rollout identity.')
param principalId string

@description('Resource id of the rollout identity (stable input for the assignment names).')
param principalResourceId string

@description('Full resource id of the custom role "AIAnimalFind Container App Image Deployer".')
param roleDefinitionId string

resource apps 'Microsoft.App/containerApps@2024-03-01' existing = [for name in appNames: {
  name: name
}]

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' existing = {
  name: environmentName
}

resource appAssignments 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for (name, i) in appNames: {
  name: guid(apps[i].id, principalResourceId, roleDefinitionId)
  scope: apps[i]
  properties: {
    roleDefinitionId: roleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
    description: 'Rollout identity updates the image of ${name} (FEAT-020).'
  }
}]

resource environmentAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(environment.id, principalResourceId, roleDefinitionId)
  scope: environment
  properties: {
    roleDefinitionId: roleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
    description: 'Rollout identity may join the Container Apps environment when it updates an app (FEAT-020).'
  }
}
