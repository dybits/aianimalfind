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

@description('Change request that last changed this deployment (tag).')
param changeRequest string

// ---- Azure SQL (INFRA-001) ----
@description('Entra admin of the SQL logical server: login name (UPN) of the user.')
param sqlEntraAdminLogin string

@description('Entra admin of the SQL logical server: object id of the user.')
param sqlEntraAdminObjectId string

@description('Name of the firewall rule for the developer machine.')
param sqlDeveloperFirewallRuleName string

@description('Developer public IPv4 address (single address; start = end).')
param sqlDeveloperIpAddress string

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
  changeRequest: changeRequest
}

resource rg 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: 'rg-aianimalfind-${env}-${regionShort}'
  location: location
  tags: union(baseTags, { component: 'platform' })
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
    serverTags: union(baseTags, { component: 'sql' })
    databases: [
      {
        name: 'auth'
        tags: union(baseTags, { component: 'auth-db' })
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
    tags: union(baseTags, { component: 'monitoring' })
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
