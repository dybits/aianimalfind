// INFRA-015 (FEAT-021 post-merge PM-01): the Application Insights tables in the workspace keep data for 30 days, as the privacy page
// promises. The component default had set these tables to 90 days while every other table of the workspace keeps 30.
// Cost: $0 (30 days is inside the free retention).

@description('Name of the Log Analytics workspace that holds the Application Insights tables.')
param workspaceName string

@description('Retention in days (interactive and total).')
@minValue(30)
@maxValue(31)
param retentionInDays int = 30

var appInsightsTables = [
  'AppAvailabilityResults'
  'AppBrowserTimings'
  'AppDependencies'
  'AppEvents'
  'AppExceptions'
  'AppGenAIContent'
  'AppMetrics'
  'AppPageViews'
  'AppPerformanceCounters'
  'AppRequests'
  'AppSystemEvents'
  'AppTraces'
]

resource workspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' existing = {
  name: workspaceName
}

resource tables 'Microsoft.OperationalInsights/workspaces/tables@2023-09-01' = [for table in appInsightsTables: {
  parent: workspace
  name: table
  properties: {
    plan: 'Analytics'
    retentionInDays: retentionInDays
    totalRetentionInDays: retentionInDays
  }
}]
