// Application Insights (workspace-based) for AiAnalysis — INFRA-004 (FEAT-007 §9).
// Cost: $0 — data lands in the existing Log Analytics workspace (daily cap 0.1 GB, inside the free 5 GB/month).
// Local auth disabled: ingestion only with an Entra token (Function MI = Monitoring Metrics Publisher).

@description('Azure region.')
param location string

@description('Component name.')
param name string

@description('Resource id of the Log Analytics workspace.')
param workspaceId string

@description('Tags.')
param tags object

resource appi 'Microsoft.Insights/components@2020-02-02' = {
  name: name
  location: location
  tags: tags
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: workspaceId
    IngestionMode: 'LogAnalytics'
    DisableLocalAuth: true
    // INFRA-015 (PM-01): the privacy page promises 30 days; the component default (90) also set the App* tables to 90.
    RetentionInDays: 30
    publicNetworkAccessForIngestion: 'Enabled'
    publicNetworkAccessForQuery: 'Enabled'
  }
}

output id string = appi.id
output name string = appi.name
// Not a secret: with local auth disabled the instrumentation key alone cannot ingest (Entra token required).
output connectionString string = appi.properties.ConnectionString
