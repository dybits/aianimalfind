// Azure SQL logical server (Entra-only auth) + free-offer serverless databases + developer firewall rule.
// Cost: $0 within the free offer (100,000 vCore-s, 32 GB data, 32 GB backup per DB per month; max 10 per subscription).
// No auditing, Defender, private endpoint or failover group (cost policy; accepted risk in INFRA-001).

@description('Azure region.')
param location string

@description('Globally unique logical server name.')
param serverName string

@description('Entra admin login (UPN).')
param entraAdminLogin string

@description('Entra admin object id.')
param entraAdminObjectId string

@description('Entra tenant id.')
param tenantId string

@description('Firewall rule name for the developer machine.')
param developerFirewallRuleName string

@description('Developer public IPv4 address.')
param developerIpAddress string

@description('Create the "Allow Azure services" rule (0.0.0.0). Human decision FEAT-007 Gate 2 Q2 (INFRA-004): Functions on Flex Consumption have no fixed outbound IP. The server stays Entra-only.')
param allowAzureServices bool = false

@description('Tags for the logical server.')
param serverTags object

@description('Databases to create on the free offer: [{ name, tags }].')
param databases array

resource server 'Microsoft.Sql/servers@2023-08-01' = {
  name: serverName
  location: location
  tags: serverTags
  properties: {
    version: '12.0'
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
    restrictOutboundNetworkAccess: 'Disabled'
    administrators: {
      administratorType: 'ActiveDirectory'
      principalType: 'User'
      login: entraAdminLogin
      sid: entraAdminObjectId
      tenantId: tenantId
      azureADOnlyAuthentication: true
    }
  }
}

// Developer machine: single IPv4.
resource developerRule 'Microsoft.Sql/servers/firewallRules@2023-08-01' = {
  parent: server
  name: developerFirewallRuleName
  properties: {
    startIpAddress: developerIpAddress
    endIpAddress: developerIpAddress
  }
}

// "Allow Azure services and resources to access this server" (0.0.0.0 - 0.0.0.0, special rule name).
// INFRA-004 (FEAT-007 Gate 2 Q2, human decision, accepted risk): any Azure-hosted client can reach the TDS endpoint,
// but authentication stays Entra-only (azureADOnlyAuthentication) and each identity is a contained user in its own DB.
resource allowAzureServicesRule 'Microsoft.Sql/servers/firewallRules@2023-08-01' = if (allowAzureServices) {
  parent: server
  name: 'AllowAllWindowsAzureIps'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

resource db 'Microsoft.Sql/servers/databases@2023-08-01' = [
  for d in databases: {
    parent: server
    name: d.name
    location: location
    tags: d.tags
    sku: {
      name: 'GP_S_Gen5'
      tier: 'GeneralPurpose'
      family: 'Gen5'
      capacity: 1 // max vCores
    }
    properties: {
      useFreeLimit: true
      freeLimitExhaustionBehavior: 'AutoPause' // hard $0: pause until next month when the free amount is used up
      // autoPauseDelay intentionally omitted: a free-limit DB with AutoPause only accepts the service default
      // (60 min for serverless). Setting 15 failed with ProvisioningDisabled (INFRA-001 apply run 1, 2026-10-04).
      minCapacity: any(json('0.5')) // vCores; schema types it as int but the API takes a decimal
      maxSizeBytes: 34359738368 // 32 GB (free-offer maximum)
      requestedBackupStorageRedundancy: 'Local'
      zoneRedundant: false
      collation: 'SQL_Latin1_General_CP1_CI_AS'
    }
  }
]

output serverFqdn string = server.properties.fullyQualifiedDomainName
output databaseIds array = [for (d, i) in databases: db[i].id]
output databaseNames array = [for d in databases: d.name]
