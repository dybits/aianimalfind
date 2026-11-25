// AcrPull on the registry for each app's system-assigned identity (INFRA-010). Registry scope (Basic has no
// repository-scoped RBAC in the legacy permission mode); pull only.

@description('Registry name.')
param registryName string

@description('Pullers: [{ principalId, principalResourceId, purpose }].')
param pullers array

// Built-in role: AcrPull
var acrPullRoleId = '7f951dda-4ed3-4680-a7ca-43fe172d538d'

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' existing = {
  name: registryName
}

resource pulls 'Microsoft.Authorization/roleAssignments@2022-04-01' = [
  for p in pullers: {
    name: guid(registry.id, p.principalResourceId, acrPullRoleId)
    scope: registry
    properties: {
      roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', acrPullRoleId)
      principalId: p.principalId
      principalType: 'ServicePrincipal'
      description: p.purpose
    }
  }
]
