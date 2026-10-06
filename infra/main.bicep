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
    serverName: 'sql-aianimalfind-${env}-${regionShort}'
    entraAdminLogin: sqlEntraAdminLogin
    entraAdminObjectId: sqlEntraAdminObjectId
    tenantId: tenant().tenantId
    developerFirewallRuleName: sqlDeveloperFirewallRuleName
    developerIpAddress: sqlDeveloperIpAddress
    serverTags: union(tagsInfra001, { component: 'sql' })
    databases: [
      {
        name: 'auth'
        tags: union(tagsInfra001, { component: 'auth-db' })
      }
    ]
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
    vaultName: 'kv-aianimalfind-${env}-${regionShort}'
    tenantId: tenant().tenantId
    softDeleteRetentionInDays: keyVaultSoftDeleteRetentionInDays
    developerPrincipalId: keyVaultDeveloperObjectId
    logAnalyticsWorkspaceId: logAnalytics.outputs.workspaceId
    tags: union(tagsInfra002, { component: 'keyvault' })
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
