// Container Apps environment (INFRA-010 decision 1A): workload-profiles environment with the Consumption profile only
// (no environment fee, no dedicated profile, no VNet, not zone redundant).
// Logs: destination 'azure-monitor' + a diagnostic setting to the existing workspace. The 'log-analytics' destination
// would need the workspace shared key, and the workspace has local auth disabled (INFRA-002) - no key ever enters Bicep.
// Cost: console/system logs count against the workspace daily cap (0.1 GB/day, free 5 GB/month).

@description('Azure region.')
param location string

@description('Environment name.')
param environmentName string

@description('Resource id of the Log Analytics workspace.')
param logAnalyticsWorkspaceId string

@description('Tags.')
param tags object

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: environmentName
  location: location
  tags: tags
  properties: {
    appLogsConfiguration: {
      destination: 'azure-monitor'
    }
    workloadProfiles: [
      {
        name: 'Consumption'
        workloadProfileType: 'Consumption'
      }
    ]
    zoneRedundant: false
    peerAuthentication: {
      mtls: {
        enabled: false // internal hops are https to the internal FQDN already (Envoy-terminated)
      }
    }
  }
}

resource logs 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'diag-${environmentName}'
  scope: environment
  properties: {
    workspaceId: logAnalyticsWorkspaceId
    logAnalyticsDestinationType: 'Dedicated'
    logs: [
      {
        category: 'ContainerAppConsoleLogs'
        enabled: true
      }
      {
        category: 'ContainerAppSystemLogs'
        enabled: true
      }
    ]
  }
}

output environmentId string = environment.id
output environmentName string = environment.name
output defaultDomain string = environment.properties.defaultDomain
