// AiAnalysis Function App on Flex Consumption (FC1) — INFRA-004 (FEAT-007 §2.1, CLAUDE.md).
// Cost: on-demand only (always-ready = 0) — $0 inside the monthly free grant (100,000 GB-s + 250,000 executions);
// above it $0.000026/GB-s + $0.40/million executions (swedencentral). Max 1 instance x 512 MB caps the burn rate.
// Identity: system-assigned MI; every connection is identity-based (no keys, no connection strings with secrets).
// App settings are NON-SECRET only (CLAUDE.md); the Claude key is read by the app from Key Vault (Anthropic--ApiKey).

@description('Azure region.')
param location string

@description('Flex Consumption plan name.')
param planName string

@description('Function App name.')
param siteName string

@description('Host storage account name (identity-based AzureWebJobsStorage + deployment container).')
param hostStorageAccountName string

@description('Deployment package container in the host storage account.')
param deploymentContainerName string = 'deploymentpackage'

@description('Runtime version of dotnet-isolated on Flex (10.0 offered in swedencentral, checked 2026-10-18).')
param dotnetVersion string = '10.0'

@description('Instance memory in MB (512 = smallest Flex size).')
@allowed([512, 2048, 4096])
param instanceMemoryMB int = 512

@description('Maximum instance count (platform minimum = 1).')
@minValue(1)
param maximumInstanceCount int = 1

@description('Application Insights resource id (Monitoring Metrics Publisher for the MI).')
param appInsightsId string

@description('Application Insights connection string (not a secret: local auth is disabled).')
param appInsightsConnectionString string

@description('Additional non-secret app settings (name -> value).')
param extraAppSettings object

@description('Tags.')
param tags object

// Built-in roles
var blobDataOwnerRoleId = 'b7e6dc6d-f1e8-4753-8033-0f276bb0955b'
var queueDataContributorRoleId = '974c5e8b-45b9-4653-ba55-5f855dd0fb88'
var monitoringMetricsPublisherRoleId = '3913510d-42f4-4e42-8a64-420c390055eb'

resource hostStorage 'Microsoft.Storage/storageAccounts@2023-05-01' existing = {
  name: hostStorageAccountName
}

resource appi 'Microsoft.Insights/components@2020-02-02' existing = {
  name: last(split(appInsightsId, '/'))
}

var baseAppSettings = {
  AzureWebJobsStorage__accountName: hostStorageAccountName
  AzureWebJobsStorage__credential: 'managedidentity'
  APPLICATIONINSIGHTS_CONNECTION_STRING: appInsightsConnectionString
  APPLICATIONINSIGHTS_AUTHENTICATION_STRING: 'Authorization=AAD'
}

var allAppSettings = union(baseAppSettings, extraAppSettings)

resource plan 'Microsoft.Web/serverfarms@2024-04-01' = {
  name: planName
  location: location
  tags: tags
  kind: 'functionapp'
  sku: {
    name: 'FC1'
    tier: 'FlexConsumption'
  }
  properties: {
    reserved: true // Linux
  }
}

resource site 'Microsoft.Web/sites@2024-04-01' = {
  name: siteName
  location: location
  tags: tags
  kind: 'functionapp,linux'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    publicNetworkAccess: 'Enabled' // Event Grid webhook delivery (phase 2) needs the public endpoint
    clientAffinityEnabled: false
    siteConfig: {
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      http20Enabled: true
      appSettings: [for s in items(allAppSettings): { name: s.key, value: s.value }]
    }
    functionAppConfig: {
      deployment: {
        storage: {
          type: 'blobContainer'
          value: '${hostStorage.properties.primaryEndpoints.blob}${deploymentContainerName}'
          authentication: {
            type: 'SystemAssignedIdentity'
          }
        }
      }
      scaleAndConcurrency: {
        maximumInstanceCount: maximumInstanceCount
        instanceMemoryMB: instanceMemoryMB
      }
      runtime: {
        name: 'dotnet-isolated'
        version: dotnetVersion
      }
    }
  }
}

// No basic-auth publishing (FTP/SCM): deploy with Entra (`func azure functionapp publish` after `az login`).
resource ftpPolicy 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-04-01' = {
  parent: site
  name: 'ftp'
  properties: {
    allow: false
  }
}

resource scmPolicy 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-04-01' = {
  parent: site
  name: 'scm'
  properties: {
    allow: false
  }
}

// Host storage roles (Flex identity-based AzureWebJobsStorage + deployment storage + timer locks) — own account only.
resource hostBlobOwner 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(hostStorage.id, site.id, blobDataOwnerRoleId)
  scope: hostStorage
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataOwnerRoleId)
    principalId: site.identity.principalId
    principalType: 'ServicePrincipal'
    description: 'AiAnalysis host storage + deployment package + marker/dead-letter (INFRA-004). Own account only.'
  }
}

resource hostQueueContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(hostStorage.id, site.id, queueDataContributorRoleId)
  scope: hostStorage
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', queueDataContributorRoleId)
    principalId: site.identity.principalId
    principalType: 'ServicePrincipal'
    description: 'AiAnalysis host queues (INFRA-004). Own account only.'
  }
}

resource metricsPublisher 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(appi.id, site.id, monitoringMetricsPublisherRoleId)
  scope: appi
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', monitoringMetricsPublisherRoleId)
    principalId: site.identity.principalId
    principalType: 'ServicePrincipal'
    description: 'Entra-authenticated telemetry ingestion (local auth disabled) (INFRA-004).'
  }
}

output siteName string = site.name
output siteId string = site.id
output principalId string = site.identity.principalId
output defaultHostName string = site.properties.defaultHostName
