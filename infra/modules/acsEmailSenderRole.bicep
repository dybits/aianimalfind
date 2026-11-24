// Custom role "AIAnimalFind ACS Email Sender" (INFRA-007, ADR-0023). Least privilege for sending e-mail through ACS
// with Entra ID (EmailClient + TokenCredential). Role definitions live at subscription scope; the role is only
// assignable inside the environment's resource group and is assigned at the Communication Service scope.
targetScope = 'subscription'

@description('Resource group the role may be assigned in (assignable scope).')
param resourceGroupName string

@description('Role name (unique per tenant).')
param roleName string = 'AIAnimalFind ACS Email Sender'

var assignableScope = '${subscription().id}/resourceGroups/${resourceGroupName}'

resource senderRole 'Microsoft.Authorization/roleDefinitions@2022-04-01' = {
  name: guid(subscription().id, resourceGroupName, roleName)
  properties: {
    roleName: roleName
    description: 'Send e-mail through Azure Communication Services with Entra ID (no keys). INFRA-007.'
    type: 'CustomRole'
    assignableScopes: [
      assignableScope
    ]
    permissions: [
      {
        actions: [
          'Microsoft.Communication/CommunicationServices/Read'
          'Microsoft.Communication/CommunicationServices/Write'
          'Microsoft.Communication/EmailServices/write'
        ]
        notActions: []
        dataActions: []
        notDataActions: []
      }
    ]
  }
}

output roleDefinitionId string = senderRole.id
output roleDefinitionGuid string = senderRole.name
