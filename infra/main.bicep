// AIAnimalFind — infrastructure entry point (subscription scope).
// Rule (human, 2026-10-04): ALL project resources of an environment live in ONE resource group
// rg-aianimalfind-<env>-<regionShort>. Add new resources as modules deployed into `rg`.
// Change requests: docs/infra/changes/INFRA-NNN-*.md (nothing is deployed without human approval).
targetScope = 'subscription'

@description('Environment name.')
@allowed(['dev', 'prod'])
param env string

@description('Azure region. The Free Trial subscription has no region policy; swedencentral stays the choice (embeddings, free-offer SQL).')
param location string = 'swedencentral'

@description('Short region code used in names (CAF): sdc = swedencentral.')
param regionShort string = 'sdc'

@description('Instance number of this deployment, appended to every name (empty for the first one, then 2, 3 and so on). Key Vault, storage, SQL and Function App names are unique in all of Azure, and a disabled or deleted subscription keeps them reserved for months: a move to a new subscription only changes this value.')
@maxLength(2)
param instance string = ''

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

// ---- ACS Email (INFRA-007, FEAT-011/012/013) ----
@description('Object id of the developer Entra user who sends real mail from local Main/Auth (same user as the SQL Entra admin).')
param emailDeveloperObjectId string

// ---- Hosting: Container Apps + ACR (INFRA-010, FEAT-018, ADR-0028) ----
@description('Image tag (= Azure DevOps build id) of the four app images in ACR. Required (ADR-0033): the sentinel "placeholder" = public placeholder image (bootstrap, CI compile); otherwise the live tag, read with tools/cd/Get-LiveImageTag.ps1. No default, so a forgotten value is a compile error and never silently resets the apps.')
@minLength(1)
param appImageTag string

@description('Public OAuth client id of Google sign-in (not a secret). Empty = Google sign-in off in Auth and Web.')
param googleClientId string = ''

@description('E-mail of the first admin (RoleManagement:BootstrapAdminEmail, Auth). Set only for the first hosted start, then empty again.')
param authBootstrapAdminEmail string = ''

@description('INFRA-026: keep the four HTTP apps (Web, gateway, Auth, Main) warm by pinning minReplicas = 1 (no cold start). TEMPORARY - on only for the pre-defence window; false (default, scale to zero, $0 idle) is a no-op vs today. Revert to false and redeploy afterwards.')
param keepWarm bool = false

@description('Issuer of the Azure DevOps service connection sc-aianimalfind-dev (workload identity federation). Empty = no federated credential yet.')
param pipelineFederatedIssuer string = ''

@description('Subject identifier of the Azure DevOps service connection sc-aianimalfind-dev. Empty = no federated credential yet.')
param pipelineFederatedSubject string = ''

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
var tagsInfra007 = union(baseTags, { changeRequest: 'INFRA-007' })
var tagsInfra010 = union(baseTags, { changeRequest: 'INFRA-010' })
var tagsInfra011 = union(baseTags, { changeRequest: 'INFRA-011' }) // FEAT-019: four container apps (env + release image)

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

// Shared names. suffix = region code + instance number (sdc, sdc3, ...).
var suffix = '${regionShort}${instance}'
var effectiveImageTag = appImageTag == 'placeholder' ? '' : appImageTag // '' = placeholder image in containerApp.bicep
var sqlServerName = 'sql-aianimalfind-${env}-${suffix}'
var keyVaultName = 'kv-aianimalfind-${env}-${suffix}'
var photosStorageName = 'staianimalfind${env}${suffix}'

// AiAnalysis names (CAF abbreviations; storage without dashes)
var aiFunctionName = 'func-aianimalfind-${env}-${suffix}'
var aiPlanName = 'asp-aianimalfind-ai-${env}-${suffix}'
var aiHostStorageName = 'stfnaianimalfind${env}${suffix}'
var aiDeadLetterStorageName = 'stdlaianimalfind${env}${suffix}' // INFRA-005 rev 2: dead-letter-only account
var aiAppInsightsName = 'appi-aianimalfind-${env}-${suffix}'
var aiOpenAiName = 'oai-aianimalfind-${env}-${suffix}'
var aiSystemTopicName = 'evgt-aianimalfind-st-${env}-${suffix}'
var aiFunctionResourceId = '${rg.id}/providers/Microsoft.Web/sites/${aiFunctionName}' // known before deployment

// ACS Email names (INFRA-007): resources are 'global' with data location Europe
var emailServiceName = 'ecs-aianimalfind-${env}-${suffix}'
var communicationServiceName = 'acs-aianimalfind-${env}-${suffix}'

// Hosting names (INFRA-010). Resource ids are known before deployment (deterministic role assignment names).
var registryName = 'craianimalfind${env}${suffix}'
var containerEnvName = 'cae-aianimalfind-${env}-${suffix}'
var pipelineIdentityName = 'id-aianimalfind-pipeline-${env}-${suffix}'
var authAppName = 'ca-aianimalfind-auth-${env}-${suffix}'
var mainAppName = 'ca-aianimalfind-main-${env}-${suffix}'
var gatewayAppName = 'ca-aianimalfind-gw-${env}-${suffix}'
var webAppName = 'ca-aianimalfind-web-${env}-${suffix}'
var authAppId = '${rg.id}/providers/Microsoft.App/containerApps/${authAppName}'
var mainAppId = '${rg.id}/providers/Microsoft.App/containerApps/${mainAppName}'
var gatewayAppId = '${rg.id}/providers/Microsoft.App/containerApps/${gatewayAppName}'
var webAppId = '${rg.id}/providers/Microsoft.App/containerApps/${webAppName}'
var pipelineIdentityId = '${rg.id}/providers/Microsoft.ManagedIdentity/userAssignedIdentities/${pipelineIdentityName}'

var resourceGroupName = 'rg-aianimalfind-${env}-${suffix}'

// Declared here, not through modules/environmentResourceGroup.bicep: every module below uses it as `scope`, and Bicep needs a start-of-deployment value for that (BCP120).
// pipeline-access.bicep declares the same group through the shared module with identical name, location and tags, so what-if shows no change.
resource rg 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: resourceGroupName
  location: location
  tags: union(tagsInfra001, { component: 'platform' })
}

// Ids of the custom roles; the definitions live only in pipeline-access.bicep (applied by a human first, ADR-0033).
module customRoles 'modules/customRoleIds.bicep' = {
  name: 'role-ids-${env}-${suffix}'
  params: {
    resourceGroupName: resourceGroupName
  }
}

module sql 'modules/sqlServer.bicep' = {
  name: 'sql-${env}-${suffix}'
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
  name: 'alert-sqlfree-${env}-${suffix}'
  scope: rg
  params: {
    actionGroupName: 'ag-aianimalfind-${env}-${suffix}'
    actionGroupShortName: 'aaf-${env}'
    alertEmail: alertEmail
    databaseIds: sql.outputs.databaseIds
    databaseNames: sql.outputs.databaseNames
    namePrefix: 'alert-aianimalfind'
    nameSuffix: '${env}-${suffix}'
    thresholdVCoreSeconds: 10000
    tags: union(tagsInfra001, { component: 'monitoring' })
    alertTags: [for d in sqlDatabases: d.alertTags]
  }
}

module logAnalytics 'modules/logAnalytics.bicep' = {
  name: 'log-${env}-${suffix}'
  scope: rg
  params: {
    location: location
    workspaceName: 'log-aianimalfind-${env}-${suffix}'
    dailyQuotaGb: '0.1'
    retentionInDays: 30
    tags: union(tagsInfra002, { component: 'monitoring' })
  }
}

module keyVault 'modules/keyVault.bicep' = {
  name: 'kv-${env}-${suffix}'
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
  name: 'st-${env}-${suffix}'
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
  name: 'stfn-${env}-${suffix}'
  scope: rg
  params: {
    location: location
    accountName: aiHostStorageName
    developerPrincipalId: aiDeveloperObjectId
    tags: union(tagsInfra004, { component: 'ai-function-storage' })
  }
}

module aiAppInsights 'modules/appInsights.bicep' = {
  name: 'appi-${env}-${suffix}'
  scope: rg
  params: {
    location: location
    name: aiAppInsightsName
    workspaceId: logAnalytics.outputs.workspaceId
    tags: union(tagsInfra004, { component: 'monitoring' })
  }
}

// INFRA-015: the App* tables keep 30 days like the rest of the workspace (privacy page).
module appInsightsTableRetention 'modules/appInsightsTableRetention.bicep' = {
  name: 'appi-retention-${env}-${suffix}'
  scope: rg
  params: {
    workspaceName: logAnalytics.outputs.workspaceName
  }
  dependsOn: [
    aiAppInsights
  ]
}

module aiFunction 'modules/functionApp.bicep' = {
  name: 'func-${env}-${suffix}'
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
  name: 'st-aidocs-${env}-${suffix}'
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
  name: 'oai-${env}-${suffix}'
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
  name: 'evgt-${env}-${suffix}'
  scope: rg
  params: {
    location: location
    topicName: aiSystemTopicName
    sourceStorageAccountName: storage.outputs.accountName
    tags: union(tagsInfra004, { component: 'ai-eventgrid' })
  }
}

module aiAnthropicSecretReader 'modules/keyVaultSecretReader.bicep' = {
  name: 'kv-secret-anthropic-${env}-${suffix}'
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
// (and the developer) can write to listing-state; the Function MI has Reader there, plus delete-only (ABAC, INFRA-018).
module aiDeadLetterStorage 'modules/deadLetterStorage.bicep' = {
  name: 'stdl-${env}-${suffix}'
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
  name: 'evgs-listingstate-${env}-${suffix}'
  scope: rg
  params: {
    systemTopicName: aiSystemTopic.outputs.topicName
    subscriptionName: 'evgs-aianimalfind-listingstate-${env}-${suffix}'
    functionAppName: aiFunction.outputs.siteName
    functionName: 'ListingStateTrigger'
    containerName: aiDocuments.outputs.listingStateContainerName
    deadLetterAccountName: aiDeadLetterStorage.outputs.accountName // rev 2 (rev 1 failed: account-scope role required)
    deadLetterContainerName: aiDeadLetterStorage.outputs.containerName
  }
}

// ================= Hosting — INFRA-010 (FEAT-018, ADR-0028) =================
// Bootstrap order (R4, ADR-0033): run 1 with appImageTag = 'placeholder' creates ACR, the environment, the four apps on a public placeholder
// image, every identity and role (AcrPull included). The pipeline then pushes the images (tag = build id), and run 2 with
// appImageTag = <build id> switches all four apps to ACR (identity pull) with port 8080 and the /alive probes.
// Bicep owns the app definition; the pipeline only pushes (ADR-0028 decision 2b).

module pipelineIdentity 'modules/pipelineIdentity.bicep' = {
  name: 'id-pipeline-${env}-${suffix}'
  scope: rg
  params: {
    location: location
    identityName: pipelineIdentityName
    federatedIssuer: pipelineFederatedIssuer
    federatedSubject: pipelineFederatedSubject
    tags: union(tagsInfra010, { component: 'pipeline-identity' })
  }
}

module registry 'modules/containerRegistry.bicep' = {
  name: 'cr-${env}-${suffix}'
  scope: rg
  params: {
    location: location
    registryName: registryName
    pushPrincipalId: pipelineIdentity.outputs.principalId
    pushPrincipalResourceId: pipelineIdentityId
    tags: union(tagsInfra010, { component: 'registry' })
  }
}

module containerEnv 'modules/containerAppsEnvironment.bicep' = {
  name: 'cae-${env}-${suffix}'
  scope: rg
  params: {
    location: location
    environmentName: containerEnvName
    logAnalyticsWorkspaceId: logAnalytics.outputs.workspaceId
    tags: union(tagsInfra010, { component: 'hosting' })
  }
}

// Host names: external apps <app>.<defaultDomain>, internal apps <app>.internal.<defaultDomain> (https, platform certificates).
var envDomain = containerEnv.outputs.defaultDomain
var authHost = '${authAppName}.internal.${envDomain}'
var mainHost = '${mainAppName}.internal.${envDomain}'
var gatewayHost = '${gatewayAppName}.${envDomain}'
// INFRA-011 / ADR-0028 amendment 1: Web calls the (external) gateway on its environment-internal address, so the
// hop stays inside the environment and Envoy appends Web's private replica address (visitor IP reaches the gateway).
var gatewayInternalHost = '${gatewayAppName}.internal.${envDomain}'
var webHost = '${webAppName}.${envDomain}'
var registryServer = registry.outputs.loginServer

// FEAT-018 section 3.3 - all values are non-secret. Secrets stay in Key Vault (only Auth reads it, in code).
var forwardedNetworks = [
  { name: 'ForwardedHeaders__KnownIPNetworks__0', value: '10.0.0.0/8' }
  { name: 'ForwardedHeaders__KnownIPNetworks__1', value: '172.16.0.0/12' }
  { name: 'ForwardedHeaders__KnownIPNetworks__2', value: '192.168.0.0/16' }
  { name: 'ForwardedHeaders__KnownIPNetworks__3', value: '100.64.0.0/10' }
  { name: 'ForwardedHeaders__KnownIPNetworks__4', value: 'fc00::/7' }
]
// M4 (FEAT-019 post-merge): a request that wakes an app from zero reaches it through one more private platform hop (100.100.0.x), so the
// browser address sits one entry further left. 3 = the browser address + the hop's own entry + one cold-start entry. This is safe for every
// app: the walk still stops at the first public address (SEC-018-05, private ranges only), so entries a caller wrote to the left are never read.
var forwardLimit = '3'
var commonEnv = concat(
  [
    { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
    // FEAT-021 (INFRA-014): not a secret (local auth is disabled, ingestion needs the app's Entra token). All four apps; AiAnalysis keeps its own setting.
    { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: aiAppInsights.outputs.connectionString }
    // INFRA-015 (L3): no exporter usage statistics to Microsoft's own resource. Azure.Monitor.OpenTelemetry.Exporter 1.10.0 reads this name.
    { name: 'APPLICATIONINSIGHTS_STATSBEAT_DISABLED', value: 'true' }
  ],
  forwardedNetworks
)
var googleEnabled = !empty(googleClientId)
var googleEnv = googleEnabled
  ? [
      { name: 'Authentication__Google__Enabled', value: 'true' }
      { name: 'Authentication__Google__ClientId', value: googleClientId }
    ]
  : [
      { name: 'Authentication__Google__Enabled', value: 'false' }
    ]
var emailEnv = [
  { name: 'Email__Provider', value: 'Acs' }
  { name: 'Email__AcsEndpoint', value: acsEmail.outputs.acsEndpoint }
  { name: 'Email__SenderAddress', value: acsEmail.outputs.senderAddress }
  { name: 'Email__SenderDisplayName', value: 'AIAnimalFind' }
  { name: 'Email__WebBaseUrl', value: 'https://${webHost}' }
]
var sqlConnection = 'Server=tcp:${sql.outputs.serverFqdn},1433;Database={0};Authentication=Active Directory Managed Identity;Encrypt=Strict;Connect Timeout=60'
var mainInternalAudience = 'aianimalfind-main-internal'

// INFRA-026: keepWarm pins exactly one always-on replica on each of the four HTTP apps (maxReplicas stays 1). false = scale to zero.
var appMinReplicas = keepWarm ? 1 : 0

var authEnv = concat(
  commonEnv,
  [
    { name: 'AllowedHosts', value: authHost }
    { name: 'ForwardedHeaders__ForwardLimit', value: forwardLimit }
    { name: 'KeyVault__Uri', value: keyVault.outputs.vaultUri }
    { name: 'Jwt__Issuer', value: 'https://${authHost}' }
    { name: 'Erasure__MainBaseUrl', value: 'https://${mainHost}' }
    { name: 'Erasure__ServiceTokenAudience', value: mainInternalAudience }
    { name: 'Database__ApplyMigrationsOnStartup', value: 'false' }
  ],
  emailEnv,
  googleEnv,
  empty(authBootstrapAdminEmail) ? [] : [{ name: 'RoleManagement__BootstrapAdminEmail', value: authBootstrapAdminEmail }]
)

var mainEnv = concat(
  commonEnv,
  [
    { name: 'AllowedHosts', value: mainHost }
    { name: 'ForwardedHeaders__ForwardLimit', value: forwardLimit }
    { name: 'ConnectionStrings__MainDb', value: format(sqlConnection, 'main') }
    { name: 'Storage__BlobEndpoint', value: storage.outputs.blobEndpoint }
    { name: 'Storage__PhotosContainer', value: storage.outputs.photosContainerName }
    { name: 'Jwt__Issuer', value: 'https://${authHost}' }
    { name: 'Jwt__Audience', value: 'aianimalfind-api' }
    { name: 'Jwt__InternalAudience', value: mainInternalAudience }
    { name: 'Jwt__InternalCaller', value: 'service:auth' }
    { name: 'AuthApi__BaseUrl', value: 'https://${authHost}/' }
    { name: 'Database__ApplyMigrationsOnStartup', value: 'false' }
  ],
  emailEnv
)

var gatewayEnv = concat(
  commonEnv,
  [
    { name: 'AllowedHosts', value: '${gatewayHost};${gatewayInternalHost}' } // exactly these two hosts, no wildcard (SEC-019-07)
    { name: 'ForwardedHeaders__ForwardLimit', value: forwardLimit }
    { name: 'Jwt__Issuer', value: 'https://${authHost}' }
    { name: 'Jwt__Audience', value: 'aianimalfind-api' }
    { name: 'Jwt__JwksUrl', value: 'https://${authHost}/.well-known/jwks.json' }
    { name: 'ReverseProxy__Clusters__auth__Destinations__auth-1__Address', value: 'https://${authHost}/' }
    { name: 'ReverseProxy__Clusters__main__Destinations__main-1__Address', value: 'https://${mainHost}/' }
  ]
)

var webEnv = concat(
  commonEnv,
  [
    { name: 'AllowedHosts', value: webHost }
    { name: 'ForwardedHeaders__ForwardLimit', value: forwardLimit }
    { name: 'AuthApi__BaseUrl', value: 'https://${gatewayInternalHost}/' }
    { name: 'MainApi__BaseUrl', value: 'https://${gatewayInternalHost}/' }
    { name: 'DataProtection__BlobUri', value: 'https://${photosStorageName}.blob.${environment().suffixes.storage}/dataprotection/web/keys.xml' }
    { name: 'DataProtection__KeyUri', value: '${keyVault.outputs.vaultUri}keys/web-dataprotection' }
  ],
  googleEnv
)

module authApp 'modules/containerApp.bicep' = {
  name: 'ca-auth-${env}-${suffix}'
  scope: rg
  params: {
    location: location
    appName: authAppName
    environmentId: containerEnv.outputs.environmentId
    external: false
    hostName: authHost
    registryServer: registryServer
    repository: 'aianimalfind/auth'
    imageTag: effectiveImageTag
    cpu: '0.25'
    memory: '0.5Gi'
    envVars: authEnv
    minReplicas: appMinReplicas
    tags: union(tagsInfra011, { component: 'auth-api' })
  }
}

module mainApp 'modules/containerApp.bicep' = {
  name: 'ca-main-${env}-${suffix}'
  scope: rg
  params: {
    location: location
    appName: mainAppName
    environmentId: containerEnv.outputs.environmentId
    external: false
    hostName: mainHost
    registryServer: registryServer
    repository: 'aianimalfind/main'
    imageTag: effectiveImageTag
    cpu: '0.5'
    memory: '1Gi' // SkiaSharp image processing
    envVars: mainEnv
    minReplicas: appMinReplicas
    tags: union(tagsInfra011, { component: 'main-api' })
  }
}

module gatewayApp 'modules/containerApp.bicep' = {
  name: 'ca-gw-${env}-${suffix}'
  scope: rg
  params: {
    location: location
    appName: gatewayAppName
    environmentId: containerEnv.outputs.environmentId
    external: true
    hostName: gatewayHost
    registryServer: registryServer
    repository: 'aianimalfind/gateway'
    imageTag: effectiveImageTag
    cpu: '0.25'
    memory: '0.5Gi'
    envVars: gatewayEnv
    minReplicas: appMinReplicas
    tags: union(tagsInfra011, { component: 'gateway' })
  }
}

module webApp 'modules/containerApp.bicep' = {
  name: 'ca-web-${env}-${suffix}'
  scope: rg
  params: {
    location: location
    appName: webAppName
    environmentId: containerEnv.outputs.environmentId
    external: true
    hostName: webHost
    registryServer: registryServer
    repository: 'aianimalfind/web'
    imageTag: effectiveImageTag
    cpu: '0.25'
    memory: '0.5Gi'
    envVars: webEnv
    stickySessions: true // Blazor Server circuits
    maxReplicas: 1 // BR-2: in-memory circuits and key cache
    minReplicas: appMinReplicas // INFRA-026: 1 when warm => exactly one replica (min 1 / max 1), no BR-2 concern
    tags: union(tagsInfra011, { component: 'web' })
  }
}

module acrPull 'modules/acrPullAssignments.bicep' = {
  name: 'role-acrpull-${env}-${suffix}'
  scope: rg
  params: {
    registryName: registry.outputs.registryName
    pullers: [
      { principalId: authApp.outputs.principalId, principalResourceId: authAppId, purpose: 'Auth pulls its image (INFRA-010).' }
      { principalId: mainApp.outputs.principalId, principalResourceId: mainAppId, purpose: 'Main pulls its image (INFRA-010).' }
      { principalId: gatewayApp.outputs.principalId, principalResourceId: gatewayAppId, purpose: 'Gateway pulls its image (INFRA-010).' }
      { principalId: webApp.outputs.principalId, principalResourceId: webAppId, purpose: 'Web pulls its image (INFRA-010).' }
    ]
  }
}

// FEAT-021 (INFRA-014): the four apps may publish telemetry to the Application Insights component (local auth is disabled).
module appInsightsPublishers 'modules/appInsightsPublisherAssignments.bicep' = {
  name: 'role-appi-publisher-${env}-${suffix}'
  scope: rg
  params: {
    appInsightsName: aiAppInsightsName
    publishers: [
      { principalId: authApp.outputs.principalId, principalResourceId: authAppId, purpose: 'Auth publishes telemetry (INFRA-014).' }
      { principalId: mainApp.outputs.principalId, principalResourceId: mainAppId, purpose: 'Main publishes telemetry (INFRA-014).' }
      { principalId: gatewayApp.outputs.principalId, principalResourceId: gatewayAppId, purpose: 'Gateway publishes telemetry (INFRA-014).' }
      { principalId: webApp.outputs.principalId, principalResourceId: webAppId, purpose: 'Web publishes telemetry (INFRA-014).' }
    ]
  }
}

// FEAT-020 (ADR-0033): the rollout identity may update the image of exactly these four apps (custom role, defined in pipeline-access.bicep).
module imageDeployer 'modules/containerAppImageDeployerAssignments.bicep' = {
  name: 'role-imagedeployer-${env}-${suffix}'
  scope: rg
  dependsOn: [
    authApp
    mainApp
    gatewayApp
    webApp
    containerEnv
  ]
  params: {
    appNames: [authAppName, mainAppName, gatewayAppName, webAppName]
    environmentName: containerEnvName
    principalId: pipelineIdentity.outputs.principalId
    principalResourceId: pipelineIdentityId
    roleDefinitionId: customRoles.outputs.imageDeployerRoleId
  }
}

// FEAT-023 (ADR-0035): the rollout identity may deploy the code package of the AiAnalysis Function App (custom role at the site) and read the packages
// in the single container deploymentpackage (Storage Blob Data Reader at that container). Role definition: pipeline-access.bicep (human-applied, run P).
module functionCodeDeployer 'modules/functionCodeDeployerAssignments.bicep' = {
  name: 'role-functiondeployer-${env}-${suffix}'
  scope: rg
  dependsOn: [
    aiFunction
    aiHostStorage
  ]
  params: {
    functionAppName: aiFunctionName
    hostStorageAccountName: aiHostStorageName
    containerName: 'deploymentpackage' // created by modules/functionStorage.bicep
    principalId: pipelineIdentity.outputs.principalId
    principalResourceId: pipelineIdentityId
    roleDefinitionId: customRoles.outputs.functionCodeDeployerRoleId
  }
}

module webDataProtection 'modules/webDataProtection.bicep' = {
  name: 'web-dataprotection-${env}-${suffix}'
  scope: rg
  params: {
    storageAccountName: storage.outputs.accountName
    vaultName: keyVault.outputs.vaultName
    webPrincipalId: webApp.outputs.principalId
    webResourceId: webAppId
    tags: union(tagsInfra010, { component: 'web-dataprotection' })
  }
}

module mainStorageRoles 'modules/mainStorageRoles.bicep' = {
  name: 'role-main-storage-${env}-${suffix}'
  scope: rg
  params: {
    storageAccountName: storage.outputs.accountName
    photosContainerName: storage.outputs.photosContainerName
    listingStateContainerName: aiDocuments.outputs.listingStateContainerName
    aiResultsContainerName: aiDocuments.outputs.aiResultsContainerName
    mainPrincipalId: mainApp.outputs.principalId
    mainResourceId: mainAppId
  }
}

// Auth: list secret names (metadata only) + read exactly its two secrets (AuthSecrets.ConfigurationKeys).
module authVaultMetadata 'modules/keyVaultMetadataReader.bicep' = {
  name: 'kv-meta-auth-${env}-${suffix}'
  scope: rg
  params: {
    vaultName: keyVault.outputs.vaultName
    principalId: authApp.outputs.principalId
    principalResourceId: authAppId
    purpose: 'Hosted Auth lists secret names for its allow-list provider; no values (INFRA-010).'
  }
}

module authSecretJwt 'modules/keyVaultSecretReader.bicep' = {
  name: 'kv-secret-auth-jwt-${env}-${suffix}'
  scope: rg
  params: {
    vaultName: keyVault.outputs.vaultName
    secretName: 'Jwt--SigningKey--PrivateKeyPem'
    principalId: authApp.outputs.principalId
    principalResourceId: authAppId
    purpose: 'Hosted Auth reads its JWT signing key only (INFRA-010, secret scope).'
  }
}

module authSecretDb 'modules/keyVaultSecretReader.bicep' = {
  name: 'kv-secret-auth-db-${env}-${suffix}'
  scope: rg
  params: {
    vaultName: keyVault.outputs.vaultName
    secretName: 'ConnectionStrings--AuthDb'
    principalId: authApp.outputs.principalId
    principalResourceId: authAppId
    purpose: 'Hosted Auth reads its (credential-free) SQL connection string only (INFRA-010, secret scope).'
  }
}

// ================= ACS Email — INFRA-007 (FEAT-011/012/013, ADR-0023/0024) =================
// Entra-only sending (disableLocalAuth). Senders today: the developer user (local Main/Auth).
// INFRA-010 assigns the same role to the Auth and Main system identities in module acsSenders (below; a separate
// module because the apps read the ACS outputs - appending them here would be a dependency cycle).
module acsEmail 'modules/communicationEmail.bicep' = {
  name: 'acs-email-${env}-${suffix}'
  scope: rg
  params: {
    emailServiceName: emailServiceName
    communicationServiceName: communicationServiceName
    dataLocation: 'Europe'
    senderRoleDefinitionId: customRoles.outputs.acsEmailSenderRoleId
    senderPrincipals: [
      {
        principalId: emailDeveloperObjectId
        principalType: 'User'
        purpose: 'Developer sends real mail from local Main/Auth (INFRA-007).'
      }
    ]
    tags: union(tagsInfra007, { component: 'email' })
  }
}

module acsSenders 'modules/acsEmailSenders.bicep' = {
  name: 'role-acs-senders-apps-${env}-${suffix}'
  scope: rg
  params: {
    communicationServiceName: acsEmail.outputs.communicationServiceName
    senderRoleDefinitionId: customRoles.outputs.acsEmailSenderRoleId
    senders: [
      { principalId: authApp.outputs.principalId, principalResourceId: authAppId, purpose: 'Hosted Auth sends verification/deletion mail (INFRA-010).' }
      { principalId: mainApp.outputs.principalId, principalResourceId: mainAppId, purpose: 'Hosted Main sends notification mail (INFRA-010).' }
    ]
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
output emailAcsEndpoint string = acsEmail.outputs.acsEndpoint // -> Email:AcsEndpoint (Main, Auth; non-secret)
output emailSenderAddress string = acsEmail.outputs.senderAddress // -> Email:SenderAddress (Main, Auth; non-secret)
// INFRA-010 (non-secret)
output registryName string = registry.outputs.registryName // -> pipeline variable AcrName
output registryLoginServer string = registryServer
output containerEnvDefaultDomain string = envDomain
output webUrl string = 'https://${webHost}' // -> Google OAuth authorised JavaScript origin (P8)
output gatewayUrl string = 'https://${gatewayHost}'
output authInternalUrl string = 'https://${authHost}'
output mainInternalUrl string = 'https://${mainHost}'
output appImages array = [authApp.outputs.image, mainApp.outputs.image, gatewayApp.outputs.image, webApp.outputs.image]
output pipelineIdentityClientId string = pipelineIdentity.outputs.clientId // -> service connection (manual WIF)
output pipelineIdentityName string = pipelineIdentity.outputs.identityName
// Managed identity names = Container App names (used by CREATE USER ... FROM EXTERNAL PROVIDER)
output authIdentityName string = authAppName
output mainIdentityName string = mainAppName
