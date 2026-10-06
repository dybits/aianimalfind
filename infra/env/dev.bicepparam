// Dev environment parameters. Personal identifiers (UPN, object id, home IP, email) are NOT committed:
// they are read from environment variables set before what-if / deploy (values listed in the local
// change requests docs/infra/changes/INFRA-001-auth-sql-dev.md and INFRA-002-key-vault-dev.md).
// The changeRequest tag is pinned per module in main.bicep (no global parameter).
using '../main.bicep'

param env = 'dev'
param location = 'swedencentral'
param regionShort = 'sdc'
param owner = readEnvironmentVariable('AAF_OWNER')

param sqlEntraAdminLogin = readEnvironmentVariable('AAF_SQL_ENTRA_ADMIN_LOGIN')
param sqlEntraAdminObjectId = readEnvironmentVariable('AAF_SQL_ENTRA_ADMIN_OID')
param sqlDeveloperFirewallRuleName = 'dev-developer'
param sqlDeveloperIpAddress = readEnvironmentVariable('AAF_DEV_IP')

param keyVaultDeveloperObjectId = readEnvironmentVariable('AAF_SQL_ENTRA_ADMIN_OID') // same developer user
param keyVaultSoftDeleteRetentionInDays = 7

param alertEmail = readEnvironmentVariable('AAF_ALERT_EMAIL')
param deployBudget = true
param budgetAmount = 8
param budgetStartDate = '2026-10-01T00:00:00Z'
