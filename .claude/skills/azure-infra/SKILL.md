---
name: azure-infra
description: Azure infrastructure conventions for AIAnimalFind — Bicep layout, naming, tags, region (swedencentral) and the single resource group, Azure SQL serverless free offer, security baseline, cost control, what-if validation and the mandatory human-approval process for any Azure change. Use when writing, reviewing or deploying infrastructure.
---

# Azure infrastructure

Sources of truth: ADR-0003 (Azure SQL for all services), ADR-0004 (services run as plain processes),
`docs/architecture/current-state.md` §7 (deployed resources), `.claude/factory.json` → `azure`, `infra/` on `main`.

## Cost policy — $100 student credit (non-negotiable)
The subscription is **Azure for Students: $100 credit total, no top-up, must last the whole diploma**.
Budget in `.claude/factory.json` → `azure.budget` (target ≈ $8/month, hard limit $12/month).
1. **Cheapest first:** for every resource choose, in this order: free tier → consumption/serverless (scale to zero)
   → smallest paid SKU. A bigger SKU only with a written reason the human approves.
2. **Share instead of duplicate:** **one Azure SQL logical server per environment** with **one free-offer serverless
   database per service** (`auth`, `main`, `ai` — database-per-service, separate identities), one Storage account,
   one Service Bus namespace, one Log Analytics workspace, one Container Apps environment / App Service plan.
3. **Dev only** for now. No prod environment, no zone redundancy, no geo-replication, no private endpoints/VNet
   (they cost money) — compensate with firewall rules + Entra-only auth, and note it as accepted risk.
4. **Every change request shows:** cost per resource per month, the cheaper alternatives considered,
   new projected monthly total, and **months of credit left** (`creditRemaining / projected monthly`).
5. **Idle = off:** serverless SQL auto-pauses by itself — keep it that way: no timers, schedulers, uptime pings or
   health probes against dev databases; stop local services and close SQL tools when done. Scale apps to zero,
   delete experiments the same day. Agent reminds the human in every report.
6. Never create: Premium/Standard SKUs when Basic/Free exists, App Gateway, Front Door, API Management (except
   Consumption), Azure Firewall, DDoS plans, NAT Gateway, Defender plans, SQL auditing to paid storage, dedicated GPU, AKS.
7. Check remaining credit before planning; if unknown or older than 14 days → ask the human.

### Cheapest choices (verify current prices with the `azure` MCP pricing tool before each plan)
| Need | Cheapest choice | Notes |
|---|---|---|
| Main/Auth API, Blazor Web | **App Service Free (F1)** Linux plan shared by all apps, or **Container Apps Consumption** (free monthly grant, min replicas 0) | Container Apps needs an image registry: avoid ACR Basic (~$5/mo) — prefer F1 code deploy; compare in the change request |
| AiAnalysis | **Functions Flex Consumption** (free monthly grant) | always-ready instances = 0 |
| Relational DB (all services) | **Azure SQL Database, General Purpose serverless, free offer** (`GP_S_Gen5`, 0.5–1 vCore, 32 GB), one DB per service on the shared server | **$0**: 100,000 vCore-s + 32 GB data + 32 GB backup per DB per month; max **10 free DBs per subscription**. Beyond the free amount: $0.5739/vCore-h (swedencentral, 2026-10-04) — avoided by `AutoPause` on exhaustion |
| Vectors | native **`VECTOR(n)`** + `VECTOR_DISTANCE` in the service's own Azure SQL DB (`ai`) | no separate vector DB; DiskANN index only when measured need (ADR-0003) |
| Geo | **`geography`** + spatial index in the same DB | NetTopologySuite in EF Core |
| Photos | **Storage Standard LRS, Hot**, lifecycle delete of orphans, thumbnails small | |
| Messaging | **Service Bus Basic** (queues only) | |
| Secrets | **Key Vault Standard** (pay per operation) | cache secrets in app |
| Embeddings / vision | **Free tier (F0)** of Azure AI Vision (available in swedencentral), else cheapest per-call option; strict per-day call limit in code | check student-subscription quota first |
| Monitoring | **Application Insights (workspace-based)** with **daily cap 0.1 GB** and sampling | |
| Free-amount alert | Metric alert on `free_amount_remaining` < 10,000 vCore-s per free DB + one email action group | $0 |
| Budget alert | `Microsoft.Consumption/budgets` at $8/month, alerts 50/80/100 % + forecast 100 % | may be unsupported by Cost Management on Azure for Students (`deployBudget=false` fallback); the offer's spending limit is the hard stop |

## Approval process (non-negotiable)
0. OPTIONS → the agent proposes the cheapest options per resource (table with prices); the **human picks**.
1. PLAN → change request `docs/infra/changes/INFRA-NNN-*.md` with what-if + cost.
2. Human approves in chat (orchestrator records `approved_by/approved_at` in the file).
3. APPLY → every mutating command additionally triggers a confirmation prompt (`.claude/hooks/azure-guard.ps1`).
4. `prod` only through Azure DevOps pipeline `infra-deploy` using an **Environment with manual approval check**.
Read-only commands (`list`, `show`, `what-if`, `validate`, `bicep build`) need no approval.

## MCP
The `azure` MCP server is started with `--read-only`: use it to list/inspect resources, policies (allowed regions),
quotas, pricing, best practices, Bicep schemas, logs. It cannot (and must not) change anything — changes = Bicep + approval.

## Subscription
Azure for Students (`cd7ac8da-…`): limited credit, spending limit On, region allow-list policy, some SKUs/quotas
unavailable (check Azure OpenAI / AI Services quota before planning).

## Region
- Policy `sys.regionrestriction` (deny) allows **only** `swedencentral`, `switzerlandnorth`, `spaincentral`,
  `polandcentral`, `italynorth` (checked 2026-10-04). Any other region fails at deployment.
- **Chosen region: `swedencentral`, short code `sdc`** (human decision, INFRA-001; AI Vision F0 available; the
  free-offer SQL databases live there). Every resource goes there unless a service is not offered in swedencentral —
  then propose another *allowed* region in the change request and let the human decide.
- `infra/main.bicep` restricts `location` with `@allowed([...])` to the five allowed regions; keep that list in sync
  with the policy.

## Resource group — exactly ONE per environment
- **All project resources of an environment live in one resource group: `rg-aianimalfind-<env>-sdc`**
  → dev: **`rg-aianimalfind-dev-sdc`**. No per-service, per-feature or per-resource-type resource groups.
- The RG is declared in `infra/main.bicep` (subscription scope); every new resource is a module with `scope: rg`.
- Subscription-scoped resources (budget) are the only exception. Never delete the resource group.

## Layout
```
infra/
  main.bicep                    # targetScope = 'subscription': creates the RG, deploys modules into it
  modules/
    sqlServer.bicep             # logical server (Entra-only) + free-offer serverless DBs + developer firewall rule
    sqlFreeAmountAlert.bicep    # action group + free_amount_remaining alert per DB
    budget.bicep                # subscription budget (targetScope = 'subscription')
    <resourceType>.bicep        # one module per new resource type (storage, serviceBus, keyVault, functionApp, ...)
  env/dev.bicepparam            # personal values via readEnvironmentVariable('AAF_*') — never committed
```
Personal identifiers (Entra admin UPN/object id, developer IP, alert email, owner) come from environment variables
`AAF_OWNER`, `AAF_SQL_ENTRA_ADMIN_LOGIN`, `AAF_SQL_ENTRA_ADMIN_OID`, `AAF_DEV_IP`, `AAF_ALERT_EMAIL`; their values
are only in the local change request. Prefer Azure Verified Modules (`br/public:avm/...`) when available.

## Naming & tags
`<abbr>-aianimalfind[-<component>]-<env>-<regionShort>` (component omitted for shared/platform resources).
Abbreviations per Microsoft CAF. Examples (dev):
| Resource | Name |
|---|---|
| Resource group | `rg-aianimalfind-dev-sdc` |
| SQL logical server | `sql-aianimalfind-dev-sdc` (`.database.windows.net`) |
| SQL databases | `auth`, `main`, `ai` (inside the server; schema = same name) |
| Action group | `ag-aianimalfind-dev-sdc` (short name `aaf-dev`) |
| Free-amount alert | `alert-aianimalfind-<db>db-free-remaining-dev-sdc` |
| Container App / Function App | `ca-aianimalfind-main-dev-sdc`, `func-aianimalfind-ai-dev-sdc` |
| Storage (no dashes, ≤ 24) | `staianimalfinddevsdc` |
| Key Vault (≤ 24, globally unique) | `kv-aianimalfind-dev-sdc` |
| Budget (subscription) | `budget-aianimalfind-monthly` |

Tags on everything: `project=aianimalfind`, `env`, `component`, `owner`, `costCenter=diploma`, `managedBy=bicep`,
`changeRequest=INFRA-NNN`.

## Baseline per resource
- **Azure SQL logical server** (one per env): `version 12.0`, `minimalTlsVersion: '1.2'`, **Entra-only**
  (`administrators.azureADOnlyAuthentication: true`, admin = the developer's Entra user; no SQL admin login/password),
  `publicNetworkAccess: 'Enabled'` with **firewall rule for the developer's single IPv4 only**; **no** `0.0.0.0`
  "Allow Azure services" rule until a service is hosted in Azure. No auditing / Defender / private endpoint /
  failover group (cost — accepted risk in the change request).
- **Azure SQL database** (one per service): `sku { name: 'GP_S_Gen5', tier: 'GeneralPurpose', family: 'Gen5', capacity: 1 }`,
  `minCapacity: 0.5`, **`useFreeLimit: true`**, **`freeLimitExhaustionBehavior: 'AutoPause'`** (hard $0 — pause until the
  1st of next month), `maxSizeBytes: 34359738368` (32 GB), `requestedBackupStorageRedundancy: 'Local'`,
  `zoneRedundant: false`, collation `SQL_Latin1_General_CP1_CI_AS`.
  **Do not set `autoPauseDelay`:** a free-limit database with `AutoPause` exhaustion only accepts the service
  default (**60 min**); setting 15 failed with `ProvisioningDisabled` (INFRA-001). Count existing free DBs before
  adding one (max 10 per subscription). Each new DB gets its own free-amount alert.
- **Service identities in SQL:** when a service runs in Azure, its managed identity gets a contained user in **its own
  database only** (`CREATE USER [<mi>] FROM EXTERNAL PROVIDER` + least-privilege roles) — T-SQL run by the Entra admin,
  documented in the change request, not Bicep. Connection strings: `Authentication=Active Directory Managed Identity`
  (Azure) / `Active Directory Default` (local), `Encrypt=Strict;Connect Timeout=60`, no passwords.
- App Service (F1) / Container Apps: system-assigned MI, HTTPS only, min replicas 0.
- Storage: `allowBlobPublicAccess=false`, shared key disabled, private container `photos`, lifecycle rule for orphans.
- Service Bus: **Basic tier, queues** `ai-requests`, `ai-results`, `user-events` (no topics needed); RBAC Sender/Receiver per service MI, DLQ alerts.
- Functions (AiAnalysis): **Flex Consumption** plan, .NET 10 isolated, system-assigned MI, identity-based connections to Service Bus/Storage/SQL, App Insights; no timer triggers that touch SQL.
- **Key Vault** (one per env, `kv-aianimalfind-<env>-sdc`): Standard, **RBAC mode** (`enableRbacAuthorization: true`,
  no access policies), soft delete on, public network access with firewall = developer IP (+ Azure services once hosted).
  It is the **only** store for secrets (CLAUDE.md), locally and in Azure. RBAC: the developer's Entra user =
  `Key Vault Secrets Officer`; each service's managed identity = `Key Vault Secrets User` (read only).
  Bicep creates the vault and role assignments but **never secret values** — the human sets them
  (`az keyvault secret set`, value from a file/prompt, never in a parameter, command history or doc).
  App settings carry only `KeyVault__Uri` or Key Vault references (`@Microsoft.KeyVault(...)`), never a secret value.
  Non-secret config in app settings (no App Configuration — costs money).
- AI Services: free tier where possible, MI auth, `disableLocalAuth=true`, daily call limit in code.
- Observability: one Log Analytics workspace (daily cap) + Application Insights with sampling; diagnostic settings only where needed (logs cost money).
- Budget: `Microsoft.Consumption/budgets` $8/month, alerts at 50/80/100 % (+ forecast 100 %) to the human's email.

## Commands
`main.bicep` is **subscription scope** → use `az deployment sub` with `-l swedencentral`. Export the `AAF_*`
variables first (current developer IP — a stale `AAF_DEV_IP` shows up as a firewall Modify in what-if).
```bash
az bicep build --file infra/main.bicep
az deployment sub validate -l swedencentral -f infra/main.bicep -p infra/env/dev.bicepparam                         # read-only
az deployment sub what-if  -l swedencentral -n INFRA-NNN-whatif -f infra/main.bicep -p infra/env/dev.bicepparam --result-format FullResourcePayloads   # read-only
az deployment sub create   -l swedencentral -n INFRA-NNN-<sha> -f infra/main.bicep -p infra/env/dev.bicepparam   # needs approval
```
Known what-if noise: the SQL provider omits `sku.tier`/`capacity`/`minCapacity` from the display — verify them
from `az bicep build` output instead.
Never: `--mode Complete` without explicit approval note, deleting the resource group, disabling purge protection,
storing keys in outputs, enabling SQL authentication (only as a recorded exception in an INFRA change request).
