// ACS Email for outgoing mail (INFRA-007, ADR-0023/0024): Email Communication Service + Azure-managed domain
// (engagement tracking off) + Communication Service with local auth disabled (Entra ID only, no keys usable).
// No diagnostic settings on purpose: the send logs contain recipient addresses.
// Never call listKeys() here and never output a key or connection string.

@description('Email Communication Service name.')
param emailServiceName string

@description('Communication Service name (globally unique: it is the endpoint host name).')
param communicationServiceName string

@description('Data residency of ACS data.')
param dataLocation string = 'Europe'

@description('Display name of the DoNotReply sender.')
param senderDisplayName string = 'AIAnimalFind'

@description('Resource id of the custom role "AIAnimalFind ACS Email Sender".')
param senderRoleDefinitionId string

@description('Identities that may send: [{ principalId, principalType (User | ServicePrincipal), purpose }]. INFRA-007: developer user; INFRA-010 appends the Auth and Main managed identities.')
param senderPrincipals array

param tags object

resource emailService 'Microsoft.Communication/emailServices@2025-09-01' = {
  name: emailServiceName
  location: 'global'
  tags: tags
  properties: {
    dataLocation: dataLocation
  }
}

resource managedDomain 'Microsoft.Communication/emailServices/domains@2025-09-01' = {
  parent: emailService
  name: 'AzureManagedDomain'
  location: 'global'
  tags: tags
  properties: {
    domainManagement: 'AzureManaged'
    userEngagementTracking: 'Disabled' // BR-13: no open/click tracking
  }
}

resource doNotReply 'Microsoft.Communication/emailServices/domains/senderUsernames@2025-09-01' = {
  parent: managedDomain
  name: 'donotreply'
  properties: {
    username: 'DoNotReply'
    displayName: senderDisplayName
  }
}

resource communicationService 'Microsoft.Communication/communicationServices@2025-09-01' = {
  name: communicationServiceName
  location: 'global'
  tags: tags
  properties: {
    dataLocation: dataLocation
    disableLocalAuth: true
    linkedDomains: [
      managedDomain.id
    ]
  }
}

resource senderAssignments 'Microsoft.Authorization/roleAssignments@2022-04-01' = [
  for p in senderPrincipals: {
    name: guid(communicationService.id, p.principalId, senderRoleDefinitionId)
    scope: communicationService
    properties: {
      roleDefinitionId: senderRoleDefinitionId
      principalId: p.principalId
      principalType: p.principalType
      description: p.purpose
    }
  }
]

output communicationServiceName string = communicationService.name
output acsEndpoint string = 'https://${communicationService.properties.hostName}'
output senderAddress string = '${doNotReply.properties.username}@${managedDomain.properties.mailFromSenderDomain}'
