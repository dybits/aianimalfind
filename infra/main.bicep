// AIAnimalFind — infrastructure entry point (subscription scope).
// Rule (human, 2026-10-04): ALL project resources of an environment live in ONE resource group
// rg-aianimalfind-<env>-<regionShort>. Add new resources as modules deployed into `rg`.
// Change requests: docs/infra/changes/INFRA-NNN-*.md (nothing is deployed without human approval).
targetScope = 'subscription'

@description('Environment name.')
@allowed(['dev', 'prod'])
param env string

@description('Azure region. Subscription policy sys.regionrestriction allows only swedencentral, switzerlandnorth, spaincentral, polandcentral, italynorth.')
@allowed(['swedencentral', 'switzerlandnorth', 'spaincentral', 'polandcentral', 'italynorth'])
param location string = 'swedencentral'

@description('Short region code used in names (CAF): sdc = swedencentral.')
param regionShort string = 'sdc'

@description('Owner tag value.')
param owner string

// ---- Azure SQL (INFRA-001) ----
@description('Entra admin of the SQL logical server: login name (UPN) of the user.')
param sqlEntraAdminLogin string

@description('Entra admin of the SQL logical server: object id of the user.')
param sqlEntraAdminObjectId string

@description('Name of the firewall rule for the developer machine.')
param sqlDeveloperFirewallRuleName string

@description('Developer public IPv4 address (single address; start = end).')
param sqlDeveloperIpAddress string

// ---- Key Vault (INFRA-002) ----
@description('Object id of the developer Entra user who gets Key Vault Secrets Officer on the vault (same user as the SQL Entra admin).')
param keyVaultDeveloperObjectId string

@description('Key Vault soft-delete retention in days (immutable after creation; purge protection is always on).')
@minValue(7)
@maxValue(90)
param keyVaultSoftDeleteRetentionInDays int = 7

// ---- Photo storage (INFRA-003) ----
@description('Object id of the developer Entra user who gets Storage Blob Data Contributor on the photos container (same user as the SQL Entra admin).')
param storageDeveloperObjectId string

// ---- AiAnalysis (INFRA-004 phase 1, FEAT-007) ----
@description('Object id of the developer Entra user who runs Main/AiAnalysis locally (same user as the SQL Entra admin).')
param aiDeveloperObjectId string

@description('Deploy the Azure OpenAI account + embedding deployment (false = Voyage fallback, FEAT-007 Clarifications).')
param deployOpenAi bool = true

@description('Name of the Key Vault secret holding the Claude API key. Created by the CLI placeholder step (never in Bicep).')
param anthropicSecretName string = 'Anthropic--ApiKey'

@description('Deploy the Event Grid subscription to the Blob trigger webhook (INFRA-005). Needs published function code (webhook validation) — false for a fresh environment until the first publish.')
param deployAiEventSubscription bool = false

// ---- Monitoring / cost ----
@description('Email address that receives alert and budget notifications.')
param alertEmail string

@description('Deploy the subscription budget (Cost Management budgets may be unsupported on the Azure for Students offer).')
param deployBudget bool = true

@description('Monthly budget in USD.')
param budgetAmount int = 8

@description('Budget start date (first day of a month, ISO 8601).')
param budgetStartDate string = '2026-10-01T00:00:00Z'

var baseTags = {
  project: 'aianimalfind'
  env: env
  owner: owner
  costCenter: 'diploma'
  managedBy: 'bicep'
}

// The changeRequest tag records the change request that created/last changed each resource, so it is pinned per
// module: deploying a new change request does not rewrite the tags of resources it does not touch.
var tagsInfra001 = union(baseTags, { changeRequest: 'INFRA-001' })
var tagsInfra002 = union(baseTags, { changeRequest: 'INFRA-002' })
var tagsInfra003 = union(baseTags, { changeRequest: 'INFRA-003' })
var tagsInfra004 = union(baseTags, { changeRequest: 'INFRA-004' })
var tagsInfra005 = union(baseTags, { changeRequest: 'INFRA-005' })

// One free-offer serverless database per service (max 10 free DBs per subscription). Each gets its own
// free-amount alert; tags of a DB and its alert are pinned to the change request that created them.
var sqlDatabases = [
  {
    name: 'auth'
    tags: union(tagsInfra001, { component: 'auth-db' })
    alertTags: union(tagsInfra001, { component: 'monitoring' })
  }
  {
    name: 'main' // INFRA-003 (FEAT-005)
    tags: union(tagsInfra003, { component: 'main-db' })
    alertTags: union(tagsInfra003, { component: 'monitoring' })
  }
  {
    name: 'ai' // INFRA-004 (FEAT-007) — free-offer slot 3 of 10
    tags: union(tagsInfra004, { component: 'ai-db' })
    alertTags: union(tagsInfra004, { component: 'monitoring' })
  }
]

// Shared names
var sqlServerName = 'sql-aianimalfind-${env}-${regionShort}'
var keyVaultName = 'kv-aianimalfind-${env}-${regionShort}'
var photosStorageName = 'staianimalfind${env}${regionShort}'

// AiAnalysis names (CAF abbreviations; storage without dashes)
var aiFunctionName = 'func-aianimalfind-${env}-${regionShort}'
var aiPlanName = 'asp-aianimalfind-ai-${env}-${regionShort}'
var aiHostStorageName = 'stfnaianimalfind${env}${regionShort}'
var aiDeadLetterStorageName = 'stdlaianimalfind${env}${regionShort}' // INFRA-005 rev 2: dead-letter-only account
var aiAppInsightsName = 'appi-aianimalfind-${env}-${regionShort}'
var aiOpenAiName = 'oai-aianimalfind-${env}-${regionShort}'
var aiSystemTopicName = 'evgt-aianimalfind-st-${env}-${regionShort}'
var aiFunctionResourceId = '${rg.id}/providers/Microsoft.Web/sites/${aiFunctionName}' // known before deployment

resource rg 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: 'rg-aianimalfind-${env}-${regionShort}'
  location: location
  tags: union(tagsInfra001, { component: 'platform' })
}

module sql 'modules/sqlServer.bicep' = {
  name: 'sql-${env}-${regionShort}'
  scope: rg
  params: {
    location: location
    serverName: sqlServerName
    entraAdminLogin: sqlEntraAdminLogin
    entraAdminObjectId: sqlEntraAdminObjectId
    tenantId: tenant().tenantId
    developerFirewallRuleName: sqlDeveloperFirewallRuleName
    developerIpAddress: sqlDeveloperIpAddress
    allowAzureServices: true // INFRA-004: FEAT-007 Gate 2 Q2 (a), human decision — server stays Entra-only
    serverTags: union(tagsInfra001, { component: 'sql' })
    databases: [for d in sqlDatabases: { name: d.name, tags: d.tags }]
  }
}

module freeAmountAlert 'modules/sqlFreeAmountAlert.bicep' = {
  name: 'alert-sqlfree-${env}-${regionShort}'
  scope: rg
  params: {
    actionGroupName: 'ag-aianimalfind-${env}-${regionShort}'
    actionGroupShortName: 'aaf-${env}'
    alertEmail: alertEmail
    databaseIds: sql.outputs.databaseIds
    databaseNames: sql.outputs.databaseNames
    namePrefix: 'alert-aianimalfind'
    nameSuffix: '${env}-${regionShort}'
    thresholdVCoreSeconds: 10000
    tags: union(tagsInfra001, { component: 'monitoring' })
    alertTags: [for d in sqlDatabases: d.alertTags]
  }
}

module logAnalytics 'modules/logAnalytics.bicep' = {
  name: 'log-${env}-${regionShort}'
  scope: rg
  params: {
    location: location
    workspaceName: 'log-aianimalfind-${env}-${regionShort}'
    dailyQuotaGb: '0.1'
    retentionInDays: 30
    tags: union(tagsInfra002, { component: 'monitoring' })
  }
}

module keyVault 'modules/keyVault.bicep' = {
  name: 'kv-${env}-${regionShort}'
  scope: rg
  params: {
    location: location
    vaultName: keyVaultName
    tenantId: tenant().tenantId
    softDeleteRetentionInDays: keyVaultSoftDeleteRetentionInDays
    developerPrincipalId: keyVaultDeveloperObjectId
    logAnalyticsWorkspaceId: logAnalytics.outputs.workspaceId
    tags: union(tagsInfra002, { component: 'keyvault' })
  }
}

module storage 'modules/storage.bicep' = {
  name: 'st-${env}-${regionShort}'
  scope: rg
  params: {
    location: location
    accountName: photosStorageName
    photosContainerName: 'photos'
    developerPrincipalId: storageDeveloperObjectId
    tags: union(tagsInfra003, { component: 'storage' })
  }
}

// ================= AiAnalysis — INFRA-004 phase 1 (FEAT-007) =================
// Phase 2 (separate change request, after the first `func publish`): Event Grid subscription -> blobs_extension webhook.

module aiHostStorage 'modules/functionStorage.bicep' = {
  name: 'stfn-${env}-${regionShort}'
  scope: rg
  params: {
    location: location
    accountName: aiHostStorageName
    developerPrincipalId: aiDeveloperObjectId
    tags: union(tagsInfra004, { component: 'ai-function-storage' })
  }
}

module aiAppInsights 'modules/appInsights.bicep' = {
  name: 'appi-${env}-${regionShort}'
  scope: rg
  params: {
    location: location
    name: aiAppInsightsName
    workspaceId: logAnalytics.outputs.workspaceId
    tags: union(tagsInfra004, { component: 'monitoring' })
  }
}

module aiFunction 'modules/functionApp.bicep' = {
  name: 'func-${env}-${regionShort}'
  scope: rg
  params: {
    location: location
    planName: aiPlanName
    siteName: aiFunctionName
    hostStorageAccountName: aiHostStorage.outputs.accountName
    appInsightsId: aiAppInsights.outputs.id
    appInsightsConnectionString: aiAppInsights.outputs.connectionString
    // Non-secret settings only. Binding connection `StateStorage` = photos/documents account (identity-based).
    extraAppSettings: {
      StateStorage__blobServiceUri: 'https://${photosStorageName}.blob.${environment().suffixes.storage}/'
      StateStorage__queueServiceUri: 'https://${photosStorageName}.queue.${environment().suffixes.storage}/'
      StateStorage__credential: 'managedidentity'
      KeyVault__Uri: keyVault.outputs.vaultUri
      ConnectionStrings__AiDb: 'Server=tcp:${sql.outputs.serverFqdn},1433;Database=ai;Authentication=Active Directory Managed Identity;Encrypt=Strict;Connect Timeout=60'
      AzureOpenAI__Endpoint: deployOpenAi ? 'https://${aiOpenAiName}.openai.azure.com/' : ''
      AzureOpenAI__EmbeddingDeployment: deployOpenAi ? 'text-embedding-3-small' : ''
      // INFRA-005 rev 2: daily replay reads dead-lettered Event Grid events (application code, ADR-0008 credential chain)
      DeadLetterStorage__blobServiceUri: 'https://${aiDeadLetterStorageName}.blob.${environment().suffixes.storage}/'
      DeadLetterStorage__containerName: 'eventgrid-deadletter'
    }
    tags: union(tagsInfra004, { component: 'ai-function' })
  }
}

module aiDocuments 'modules/aiDocumentStorage.bicep' = {
  name: 'st-aidocs-${env}-${regionShort}'
  scope: rg
  params: {
    accountName: storage.outputs.accountName
    photosContainerName: storage.outputs.photosContainerName
    functionPrincipalId: aiFunction.outputs.principalId
    functionResourceId: aiFunctionResourceId
    developerPrincipalId: aiDeveloperObjectId
  }
}

module aiOpenAi 'modules/openAi.bicep' = if (deployOpenAi) {
  name: 'oai-${env}-${regionShort}'
  scope: rg
  params: {
    location: location
    accountName: aiOpenAiName
    embeddingSkuName: 'DataZoneStandard' // FEAT-007 Gate 2 Q3 (a)
    embeddingCapacity: 10
    functionPrincipalId: aiFunction.outputs.principalId
    functionResourceId: aiFunctionResourceId
    developerPrincipalId: aiDeveloperObjectId
    tags: union(tagsInfra004, { component: 'ai-openai' })
  }
}

module aiSystemTopic 'modules/eventGridSystemTopic.bicep' = {
  name: 'evgt-${env}-${regionShort}'
  scope: rg
  params: {
    location: location
    topicName: aiSystemTopicName
    sourceStorageAccountName: storage.outputs.accountName
    deadLetterAccountName: aiHostStorage.outputs.accountName
    tags: union(tagsInfra004, { component: 'ai-eventgrid' })
  }
}

module aiAnthropicSecretReader 'modules/keyVaultSecretReader.bicep' = {
  name: 'kv-secret-anthropic-${env}-${regionShort}'
  scope: rg
  params: {
    vaultName: keyVault.outputs.vaultName
    secretName: anthropicSecretName
    principalId: aiFunction.outputs.principalId
    principalResourceId: aiFunctionResourceId
    purpose: 'AiAnalysis Function MI reads the Claude API key only (INFRA-004, secret scope).'
  }
}

// ================= AiAnalysis — INFRA-005 (= INFRA-004 phase 2, FEAT-007) =================
// listing-state/*.json BlobCreated -> ListingStateTrigger (Blob trigger, Event Grid source). Only Main's identity
// (today the developer, Main runs locally) can write to listing-state; the Function MI has Reader there.
module aiDeadLetterStorage 'modules/deadLetterStorage.bicep' = {
  name: 'stdl-${env}-${regionShort}'
  scope: rg
  params: {
    location: location
    accountName: aiDeadLetterStorageName
    systemTopicName: aiSystemTopic.outputs.topicName
    functionPrincipalId: aiFunction.outputs.principalId
    functionResourceId: aiFunctionResourceId
    developerPrincipalId: aiDeveloperObjectId
    tags: union(tagsInfra005, { component: 'ai-deadletter-storage' })
  }
}

module aiStateSubscription 'modules/eventGridBlobTriggerSubscription.bicep' = if (deployAiEventSubscription) {
  name: 'evgs-listingstate-${env}-${regionShort}'
  scope: rg
  params: {
    systemTopicName: aiSystemTopic.outputs.topicName
    subscriptionName: 'evgs-aianimalfind-listingstate-${env}-${regionShort}'
    functionAppName: aiFunction.outputs.siteName
    functionName: 'ListingStateTrigger'
    containerName: aiDocuments.outputs.listingStateContainerName
    deadLetterAccountName: aiDeadLetterStorage.outputs.accountName // rev 2 (rev 1 failed: account-scope role required)
    deadLetterContainerName: aiDeadLetterStorage.outputs.containerName
  }
}

module budget 'modules/budget.bicep' = if (deployBudget) {
  name: 'budget-${env}'
  params: {
    budgetName: 'budget-aianimalfind-monthly'
    amount: budgetAmount
    startDate: budgetStartDate
    contactEmail: alertEmail
  }
}

output resourceGroupName string = rg.name
output sqlServerFqdn string = sql.outputs.serverFqdn
output sqlDatabaseNames array = sql.outputs.databaseNames
output keyVaultName string = keyVault.outputs.vaultName
output keyVaultUri string = keyVault.outputs.vaultUri
output logAnalyticsWorkspaceName string = logAnalytics.outputs.workspaceName
output storageAccountName string = storage.outputs.accountName
output storageBlobEndpoint string = storage.outputs.blobEndpoint
output photosContainerName string = storage.outputs.photosContainerName
output aiFunctionName string = aiFunction.outputs.siteName
output aiFunctionHostName string = aiFunction.outputs.defaultHostName
output aiFunctionPrincipalId string = aiFunction.outputs.principalId
output aiHostStorageName string = aiHostStorage.outputs.accountName
output aiAppInsightsName string = aiAppInsights.outputs.name
output aiOpenAiEndpoint string = deployOpenAi ? aiOpenAi!.outputs.endpoint : ''
output aiSystemTopicName string = aiSystemTopic.outputs.topicName
output listingStateContainerName string = aiDocuments.outputs.listingStateContainerName
output aiResultsContainerName string = aiDocuments.outputs.aiResultsContainerName
