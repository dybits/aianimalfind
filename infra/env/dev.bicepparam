// Dev environment parameters. Personal identifiers (UPN, object id, home IP, email) are NOT committed:
// they are read from environment variables set before what-if / deploy (values listed in the local
// change request docs/infra/changes/INFRA-001-auth-sql-dev.md).
using '../main.bicep'

param env = 'dev'
param location = 'swedencentral'
param regionShort = 'sdc'
param owner = readEnvironmentVariable('AAF_OWNER')
param changeRequest = 'INFRA-001'

param sqlEntraAdminLogin = readEnvironmentVariable('AAF_SQL_ENTRA_ADMIN_LOGIN')
param sqlEntraAdminObjectId = readEnvironmentVariable('AAF_SQL_ENTRA_ADMIN_OID')
param sqlDeveloperFirewallRuleName = 'dev-developer'
param sqlDeveloperIpAddress = readEnvironmentVariable('AAF_DEV_IP')

param alertEmail = readEnvironmentVariable('AAF_ALERT_EMAIL')
param deployBudget = true
param budgetAmount = 8
param budgetStartDate = '2026-10-01T00:00:00Z'
