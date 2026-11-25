// Azure Container Registry Basic for the four HTTP app images (INFRA-010 decision 2C, ADR-0028).
// Cost: Basic $0.1666/day (~$5.07/month, 10 GB included). No admin user, no anonymous pull, no tokens/scope maps:
// the pipeline pushes with its workload-identity principal (AcrPush) and the apps pull with their system-assigned
// managed identities (AcrPull, assigned in acrPullAssignments.bicep). Never output or list credentials here.

@description('Azure region.')
param location string

@description('Registry name (5-50 lowercase letters/digits, globally unique).')
@minLength(5)
@maxLength(50)
param registryName string

@description('Principal id of the pipeline identity (service connection sc-aianimalfind-dev) that pushes images.')
param pushPrincipalId string

@description('Resource id of the pipeline identity (deterministic role assignment name; known before deployment).')
param pushPrincipalResourceId string

@description('Tags.')
param tags object

// Built-in role: AcrPush (pull/read + push/write; no delete, no registry management).
var acrPushRoleId = '8311e382-0749-4cb8-b61a-304f252e45ec'

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: registryName
  location: location
  tags: tags
  sku: {
    name: 'Basic'
  }
  properties: {
    adminUserEnabled: false
    // anonymous pull: not settable in 2023-07-01 and not available on Basic at all (Standard/Premium only) - always off
    dataEndpointEnabled: false
    publicNetworkAccess: 'Enabled' // no private endpoints (cost, accepted risk R5); Entra-only access
    networkRuleBypassOptions: 'AzureServices'
    zoneRedundancy: 'Disabled'
  }
}

// Unconditional on purpose: a condition on a runtime principal id is invisible to what-if.
resource pipelinePush 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, pushPrincipalResourceId, acrPushRoleId)
  scope: registry
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', acrPushRoleId)
    principalId: pushPrincipalId
    principalType: 'ServicePrincipal'
    description: 'Azure DevOps service connection sc-aianimalfind-dev pushes the app images (INFRA-010, SEC-018-04). Registry scope, push only.'
  }
}

output registryName string = registry.name
output registryId string = registry.id
output loginServer string = registry.properties.loginServer
