// Log Analytics workspace — the one workspace of the environment (Key Vault audit now, App Insights later).
// Cost: $0 — Analytics Logs ingestion is free for the first 5 GB/month (per billing account); the daily cap
// (0.1 GB/day => max ~3.1 GB/month) keeps it inside the free grant; retention up to 31 days is free.

@description('Azure region.')
param location string

@description('Workspace name.')
param workspaceName string

@description('Daily ingestion cap in GB (string, e.g. "0.1"; Bicep has no decimal literal). Ingestion stops for the rest of the day when reached.')
param dailyQuotaGb string = '0.1'

@description('Retention in days (30 = inside the free 31 days).')
@minValue(30)
@maxValue(31)
param retentionInDays int = 30

@description('Tags.')
param tags object

resource workspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: workspaceName
  location: location
  tags: tags
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: retentionInDays
    workspaceCapping: {
      dailyQuotaGb: json(dailyQuotaGb)
    }
    features: {
      enableLogAccessUsingOnlyResourcePermissions: true
      disableLocalAuth: true
    }
    publicNetworkAccessForIngestion: 'Enabled'
    publicNetworkAccessForQuery: 'Enabled'
  }
}

output workspaceId string = workspace.id
output workspaceName string = workspace.name
