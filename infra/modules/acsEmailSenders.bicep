// ACS sender role for the hosted Auth and Main identities (INFRA-010). Same role and scope as the developer assignment of
// INFRA-007 (custom role "AIAnimalFind ACS Email Sender" at the Communication Service). A separate module instead of
// appending to communicationEmail.bicep's senderPrincipals: the apps need the ACS outputs (endpoint, sender address) in
// their env vars, and the ACS module would need the apps' principal ids - a dependency cycle.
// PM-018-02: Microsoft documents Read + Write + EmailServices/write as the minimum for Entra-based sending and the
// provider has no email data action, so the role cannot be narrowed (accepted risk in the change request).

param communicationServiceName string
param senderRoleDefinitionId string

@description('[{ principalId, principalResourceId, purpose }]')
param senders array

resource communicationService 'Microsoft.Communication/communicationServices@2025-09-01' existing = {
  name: communicationServiceName
}

resource assignments 'Microsoft.Authorization/roleAssignments@2022-04-01' = [
  for s in senders: {
    name: guid(communicationService.id, s.principalResourceId, senderRoleDefinitionId)
    scope: communicationService
    properties: {
      roleDefinitionId: senderRoleDefinitionId
      principalId: s.principalId
      principalType: 'ServicePrincipal'
      description: s.purpose
    }
  }
]
