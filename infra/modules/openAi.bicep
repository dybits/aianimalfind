// Azure OpenAI account + text-embedding-3-small deployment — INFRA-004 (FEAT-007, ADR-0017, Gate 2 Q3 (a)).
// Cost: S0 has no base fee; pay per token (DataZoneStandard ≈ $0.022-0.025 per 1M tokens; ~100 tokens per listing).
// Entra only: disableLocalAuth (no API keys usable). Public endpoint (no private endpoint — cost policy).
// DataZoneStandard = processing stays inside the EU data zone.

@description('Azure region.')
param location string

@description('Account name (also the custom subdomain, globally unique).')
param accountName string

@description('Embedding deployment name (= model name).')
param embeddingDeploymentName string = 'text-embedding-3-small'

@description('Embedding model version.')
param embeddingModelVersion string = '1'

@description('Deployment SKU (human decision Gate 2 Q3: DataZoneStandard).')
@allowed(['DataZoneStandard', 'GlobalStandard'])
param embeddingSkuName string = 'DataZoneStandard'

@description('Deployment capacity in units of 1,000 tokens per minute.')
param embeddingCapacity int = 10

@description('Principal id of the AiAnalysis Function App managed identity (Cognitive Services OpenAI User).')
param functionPrincipalId string

@description('Resource id of the Function App (deterministic role assignment names; known before deployment).')
param functionResourceId string

@description('Object id of the developer Entra user (Cognitive Services OpenAI User, for the local function).')
param developerPrincipalId string

@description('Tags.')
param tags object

// Built-in role: Cognitive Services OpenAI User (inference only; no keys, no deployment management).
var openAiUserRoleId = '5e0bd9bd-7b93-4f28-af87-19fc36ad61bd'

resource account 'Microsoft.CognitiveServices/accounts@2024-10-01' = {
  name: accountName
  location: location
  tags: tags
  kind: 'OpenAI'
  sku: {
    name: 'S0'
  }
  properties: {
    customSubDomainName: accountName
    disableLocalAuth: true
    publicNetworkAccess: 'Enabled'
    networkAcls: {
      defaultAction: 'Allow'
      ipRules: []
      virtualNetworkRules: []
    }
    restrictOutboundNetworkAccess: false
  }
}

resource embedding 'Microsoft.CognitiveServices/accounts/deployments@2024-10-01' = {
  parent: account
  name: embeddingDeploymentName
  sku: {
    name: embeddingSkuName
    capacity: embeddingCapacity
  }
  properties: {
    model: {
      format: 'OpenAI'
      name: 'text-embedding-3-small'
      version: embeddingModelVersion
    }
    versionUpgradeOption: 'NoAutoUpgrade' // vector size/space must not change silently
  }
}

resource functionOpenAiUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(account.id, functionResourceId, openAiUserRoleId)
  scope: account
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', openAiUserRoleId)
    principalId: functionPrincipalId
    principalType: 'ServicePrincipal'
    description: 'AiAnalysis Function MI calls the embedding deployment (INFRA-004, ADR-0017).'
  }
}

resource developerOpenAiUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(account.id, developerPrincipalId, openAiUserRoleId)
  scope: account
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', openAiUserRoleId)
    principalId: developerPrincipalId
    principalType: 'User'
    description: 'Developer runs AiAnalysis locally via az login (INFRA-004).'
  }
}

output accountName string = account.name
output endpoint string = account.properties.endpoint
output embeddingDeploymentName string = embedding.name
