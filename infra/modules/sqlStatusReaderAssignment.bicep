// SQL Status Reader for the migrator identity (FEAT-024, ADR-0036): one assignment at resource-group scope, nothing else.
// Module of the human-applied pipeline-access.bicep (a role assignment below subscription scope needs its own scope).

@description('Principal (object) id of the migrator identity.')
param principalId string

@description('Full resource id of the custom role "AIAnimalFind SQL Status Reader".')
param roleDefinitionId string

@description('Stable seed for the assignment name (the migrator identity name).')
param nameSeed string

resource statusReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(subscription().id, resourceGroup().id, nameSeed, roleDefinitionId)
  properties: {
    roleDefinitionId: roleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
    description: 'Migrator identity reads the SQL server and database status only (FEAT-024).'
  }
}
