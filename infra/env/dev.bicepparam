// Dev environment parameters. Personal identifiers (UPN, object id, home IP, email) are NOT committed:
// they are read from environment variables set before what-if / deploy (values listed in the local
// change requests docs/infra/changes/INFRA-001-auth-sql-dev.md, INFRA-002-key-vault-dev.md, INFRA-003-main-db-photos-storage-dev.md,
// INFRA-004-ai-phase1-dev.md).
// The changeRequest tag is pinned per module in main.bicep (no global parameter).
using '../main.bicep'

param env = 'dev'
param location = 'swedencentral'
param regionShort = 'sdc'
param instance = '2' // 2026-11-24: second subscription (Free Trial); the first (Azure for Students, names ...-sdc) is disabled
param owner = readEnvironmentVariable('AAF_OWNER')

param sqlEntraAdminLogin = readEnvironmentVariable('AAF_SQL_ENTRA_ADMIN_LOGIN')
param sqlEntraAdminObjectId = readEnvironmentVariable('AAF_SQL_ENTRA_ADMIN_OID')
param sqlDeveloperFirewallRuleName = 'dev-developer'
param sqlDeveloperIpAddress = readEnvironmentVariable('AAF_DEV_IP')

param keyVaultDeveloperObjectId = readEnvironmentVariable('AAF_SQL_ENTRA_ADMIN_OID') // same developer user
param keyVaultSoftDeleteRetentionInDays = 7

param storageDeveloperObjectId = readEnvironmentVariable('AAF_SQL_ENTRA_ADMIN_OID') // same developer user (INFRA-003)

param aiDeveloperObjectId = readEnvironmentVariable('AAF_SQL_ENTRA_ADMIN_OID') // same developer user (INFRA-004)
param deployOpenAi = true // false only if the Azure OpenAI quota check fails (Voyage fallback, FEAT-007)
param anthropicSecretName = 'Anthropic--ApiKey' // placeholder created by CLI, value set by the human only
param deployAiEventSubscription = true // INFRA-009: func code published 2026-11-24 (ListingStateTrigger + DailyMaintenance), blobs_extension key present

param emailDeveloperObjectId = readEnvironmentVariable('AAF_SQL_ENTRA_ADMIN_OID') // same developer user (INFRA-007, ACS sender role)

param alertEmail =readEnvironmentVariable('AAF_ALERT_EMAIL')
param deployBudget = true
param budgetAmount = 8
param budgetStartDate = '2026-11-01T00:00:00Z'
