// Dev environment parameters. Personal identifiers (UPN, object id, home IP, email) are NOT committed:
// they are read from environment variables set before what-if / deploy (values listed in the local
// change requests docs/infra/changes/INFRA-001-auth-sql-dev.md, INFRA-002-key-vault-dev.md, INFRA-003-main-db-photos-storage-dev.md,
// INFRA-004-ai-phase1-dev.md).
// The changeRequest tag is pinned per module in main.bicep (no global parameter).
using '../main.bicep'

param env = 'dev'
param location = 'swedencentral'
param regionShort = 'sdc'
param instance = '3' // 2026-12-15: third subscription (Free Trial); names ...-sdc and ...-sdc2 belong to closed subscriptions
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
param deployAiEventSubscription = true // on since run D on instance 3 (INFRA-024, 2026-12-15): the function code is published

param emailDeveloperObjectId = readEnvironmentVariable('AAF_SQL_ENTRA_ADMIN_OID') // same developer user (INFRA-007, ACS sender role)

// ---- Hosting (INFRA-010) ----
// No default (ADR-0033): a missing AAF_IMAGE_TAG is an error. 'placeholder' = bootstrap run / CI compile; otherwise the live tag:
// AAF_IMAGE_TAG=$(pwsh tools/cd/Get-LiveImageTag.ps1 -ResourceGroup <rg> -AcrName <acr> -NameSuffix <suffix>)
param appImageTag = readEnvironmentVariable('AAF_IMAGE_TAG')
param googleClientId = '729125883378-vd577nc3pg89euvahc5hglee0gk50bpp.apps.googleusercontent.com' // public OAuth client id, not a secret
// INFRA-026: keep the four HTTP apps warm (minReplicas 1). TEMPORARY - set AAF_KEEP_WARM=true only for the pre-defence window, then unset/false and redeploy. Default false = scale to zero ($0 idle, no-op vs today).
param keepWarm = toLower(readEnvironmentVariable('AAF_KEEP_WARM', 'false')) == 'true'
param authBootstrapAdminEmail = readEnvironmentVariable('AAF_BOOTSTRAP_ADMIN_EMAIL', '') // personal: first hosted start only, then unset
// Shown by Azure DevOps when the human creates sc-aianimalfind-dev (manual workload identity federation); empty until then.
param pipelineFederatedIssuer = readEnvironmentVariable('AAF_ADO_WIF_ISSUER', '')
param pipelineFederatedSubject = readEnvironmentVariable('AAF_ADO_WIF_SUBJECT', '')

param alertEmail =readEnvironmentVariable('AAF_ALERT_EMAIL')
param deployBudget = true
param budgetAmount = 8
param budgetStartDate = '2026-12-01T00:00:00Z'
