// Monitoring Metrics Publisher on the Application Insights component for each app's system-assigned identity (INFRA-014, FEAT-021).
// The component has local auth disabled, so telemetry is ingested only with an Entra token. Scope = the one component; publish only.

@description('Application Insights component name.')
param appInsightsName string

@description('Publishers: [{ principalId, principalResourceId, purpose }].')
param publishers array

// Built-in role: Monitoring Metrics Publisher
var monitoringMetricsPublisherRoleId = '3913510d-42f4-4e42-8a64-420c390055eb'

resource appi 'Microsoft.Insights/components@2020-02-02' existing = {
  name: appInsightsName
}

resource publishes 'Microsoft.Authorization/roleAssignments@2022-04-01' = [
  for p in publishers: {
    name: guid(appi.id, p.principalResourceId, monitoringMetricsPublisherRoleId)
    scope: appi
    properties: {
      roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', monitoringMetricsPublisherRoleId)
      principalId: p.principalId
      principalType: 'ServicePrincipal'
      description: p.purpose
    }
  }
]
