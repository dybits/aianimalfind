// Identity of the Azure DevOps service connection sc-aianimalfind-dev (INFRA-010, SEC-018-04 / PM-018-01).
// A user-assigned managed identity (free) instead of an app registration: it lives in Bicep, so it is reproducible on the
// next subscription move, and it has no client secret. Azure DevOps signs in with workload identity federation: the
// federated credential trusts exactly one issuer + subject, which Azure DevOps shows when the human creates the
// service connection (manual "Workload identity federation" type). Until both values are set, no credential is created
// and nobody can sign in as this identity. Its only role is AcrPush on the registry (containerRegistry.bicep).

@description('Azure region.')
param location string

@description('Managed identity name.')
param identityName string

@description('Issuer URL shown by Azure DevOps for the service connection. Empty = no federated credential yet.')
param federatedIssuer string = ''

@description('Subject identifier shown by Azure DevOps for the service connection. Empty = no federated credential yet.')
param federatedSubject string = ''

@description('Tags.')
param tags object

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: identityName
  location: location
  tags: tags
}

resource adoFederation 'Microsoft.ManagedIdentity/userAssignedIdentities/federatedIdentityCredentials@2023-01-31' = if (!empty(federatedIssuer) && !empty(federatedSubject)) {
  parent: identity
  name: 'ado-sc-aianimalfind-dev'
  properties: {
    issuer: federatedIssuer
    subject: federatedSubject
    audiences: [
      'api://AzureADTokenExchange'
    ]
  }
}

output principalId string = identity.properties.principalId
output clientId string = identity.properties.clientId
output resourceId string = identity.id
output identityName string = identity.name
