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

@description('Name of the federated credential (FEAT-020: one credential per identity).')
param federatedCredentialName string = 'ado-sc-aianimalfind-dev'

@description('ReadOnly management lock on the identity (FEAT-020 S2): only the human (Owner) can change or delete the identity or its credentials.')
param readOnlyLock bool = false

@description('Tags.')
param tags object

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: identityName
  location: location
  tags: tags
}

resource adoFederation 'Microsoft.ManagedIdentity/userAssignedIdentities/federatedIdentityCredentials@2023-01-31' = if (!empty(federatedIssuer) && !empty(federatedSubject)) {
  parent: identity
  name: federatedCredentialName
  properties: {
    issuer: federatedIssuer
    subject: federatedSubject
    audiences: [
      'api://AzureADTokenExchange'
    ]
  }
}

// Created after the credential, otherwise the credential could not be written under the lock.
resource identityLock 'Microsoft.Authorization/locks@2020-05-01' = if (readOnlyLock) {
  name: 'lock-readonly-${identityName}'
  scope: identity
  dependsOn: [
    adoFederation
  ]
  properties: {
    level: 'ReadOnly'
    notes: 'FEAT-020: identity and federated credential are changed by the human only (pipeline-access.bicep).'
  }
}

output principalId string = identity.properties.principalId
output clientId string = identity.properties.clientId
output resourceId string = identity.id
output identityName string = identity.name
