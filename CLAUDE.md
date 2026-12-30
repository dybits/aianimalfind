# AIAnimalFind — AI-powered platform for lost & found pets

Users publish **lost** and **found** pet listings (photos, location, date, species, description).
An AI service describes every listing (Claude reads the photos and the author's text → traits), turns the traits into a
text embedding, and finds/ranks likely matches between lost and found animals: exact microchip match first, then vector
similarity + context (location, date, species, attributes).

## Tech stack (fixed decisions)
- **.NET 10 / C# 14** for all services. **No .NET Aspire for now** (decision 2026-10-04 — services run directly with `dotnet run`; ADR-0004 still stands).
- **Frontend:** Blazor Web App (.NET 10), **static SSR + BFF endpoints** (no interactive render modes, ADR-0011). Public site + `/admin` area.
- **API gateway:** `src/Gateway/Gateway.Api` (YARP) — the single entry point for the browser/Web: routes to Auth and Main,
  JWT via JWKS, rate limits, forwarded headers, no `/internal/**` route (ADR-0029).
- **3 microservices** (database per service; HTTP for queries, **JSON documents in Blob Storage + Event Grid** for async
  messages between Main and AiAnalysis — no Service Bus, ADR-0016/0017/0018):
  - `Auth` — ASP.NET Core Identity: **email + password and Google login** (every user has an account, no guest
    posting), issues JWT. Roles: `User`, `Moderator`, `Admin`.
  - `Main` — core API: listings, photo upload to Azure Blob Storage, search, matches read-model, moderation/admin.
  - `AiAnalysis` — **Azure Functions** (.NET 10 isolated, Flex Consumption), **Event Grid blob trigger** on the
    `listing-state/{id}.json` documents Main writes. Claude extracts traits from the photos + text, Azure OpenAI makes a
    text embedding (behind `ITextEmbeddingProvider`, `VECTOR(1536)`) stored in Azure SQL, hybrid ranking runs, results go
    back to Main as `ai-results` documents; one marker-guarded daily timer (`DailyMaintenance`). (ADR-0016/0017/0018,
    ADR-0002 superseded.)
- **Data:** **Azure SQL Database** (serverless / free offer), database per service — relational, normalised + native `VECTOR` type + `VECTOR_DISTANCE` for embeddings, `geography` for location. EF Core 10 (SQL Server provider). (Decision 2026-10-04, supersedes PostgreSQL in ADR-0001 — ADR-0003.)
  **One server, one database per service** (`auth`, `main`, `ai`) to save cost.
- **Budget:** Azure **Free Trial** (subscription `6048c999…` since 2026-12-15, instance 3, names `-sdc3`; **$200 credit until
  about 2027-01-14**, end date to be confirmed in the portal; the earlier subscriptions, Students and `c2a9bfcf…`, must not be
  touched; on expiry the project moves again — `docs/infra/subscription-migration-runbook.md`) — cheapest tiers only, every Azure resource chosen and approved by the human (`/infra`).
- **Secrets:** **Azure Key Vault is the only place for secrets — locally and in Azure** (decision 2026-10-04).
  Apps read it through the Key Vault configuration provider with `DefaultAzureCredential` (`az login` locally,
  Managed Identity in Azure). Rules in "Coding rules" below.
- **API docs:** every HTTP API publishes **OpenAPI 3.0** + **Scalar** UI (diploma criterion).
- **Cloud:** Azure. Auth, Main, gateway, Web: **Azure Container Apps** (consumption, ACR Basic; Auth/Main internal, gateway/Web
  external — ADR-0028; deployed by INFRA-010, live since 2026-11-25); AiAnalysis: Azure Functions Flex Consumption.
- **E-mail:** Azure Communication Services (Azure-managed domain, INFRA-007); `Email:Provider=Pickup` locally.
- **ALM:** Azure DevOps (Boards for work items, Repos for PRs, Pipelines for CI/CD).
- **Language:** English only UI.

**Architecture docs** (owned by the solution-architect agent):
- `docs/architecture/current-state.md` — **as-built, always the latest implementation on `main`**. Read this first.
- `docs/architecture/overview.md` — target architecture. `docs/architecture/adr/` — decisions.

## Repository layout (target)
```
src/
  BuildingBlocks/Contracts/   # integration events, shared DTOs  (no AppHost/ServiceDefaults — ADR-0004)
  BuildingBlocks/Email/       # e-mail sending (ACS / Pickup), throttles
  BuildingBlocks/Observability/  # OpenTelemetry / Application Insights setup (ADR-0030)
  Gateway/Gateway.Api         # YARP API gateway (ADR-0029)
  Services/Auth/{Auth.Api, Auth.Infrastructure}
  Services/Main/{Main.Api, Main.Application, Main.Domain, Main.Infrastructure}
  Services/AiAnalysis/{AiAnalysis.Functions, AiAnalysis.Application, AiAnalysis.Domain, AiAnalysis.Infrastructure}
  Web/AIAnimalFind.Web                                     # Blazor
tests/
  <Project>.UnitTests   (unit tests only)  ·  AIAnimalFind.Web.E2ETests (2 Playwright tests, skipped by default)
infra/   (Bicep)          azure-pipelines.yml          tools/ (CI scripts, coverage)          db/ (DB expert package)
docs/    architecture/ · features/ · factory/ · infra/ · deploy/ · product/backlog.md   (local, never committed)
```

## Coding rules (short — details in `.claude/skills/dotnet-conventions`)
- Clean Architecture per service: Domain ← Application ← Infrastructure/Api. No EF types in Domain.
- Minimal APIs grouped by feature, `TypedResults`, FluentValidation, `ProblemDetails` for errors.
- Nullable enabled, warnings as errors, `async` all the way, `CancellationToken` on every I/O method.
- Every endpoint documented in OpenAPI 3.0 (summary, description, request/response examples, error codes) — visible in Scalar.
- Every endpoint has explicit authorization (`RequireAuthorization(...)` or `AllowAnonymous()` with a reason).
- **All secrets live in Azure Key Vault** — API keys, client secrets (e.g. Google OAuth), private keys/certificates
  (e.g. JWT signing key), passwords, SAS tokens, connection strings that contain credentials. Never in code,
  `appsettings*.json`, `.bicepparam`, pipeline YAML, user-secrets, `.env` files, logs or docs.
  - First prefer **no secret at all**: Managed Identity / Entra auth (SQL, Storage, Service Bus, AI services).
  - Secret names mirror config keys with `--` for `:` (`Jwt--SigningKey--PrivateKeyPem`); code reads them via
    `IConfiguration`/Options, never via the Key Vault SDK in business code. Only the vault URI (`KeyVault:Uri`) is in appsettings.
  - Locally the app reads the same vault with `az login`; unit tests never touch Key Vault (in-memory config).
  - New secret needed → it goes in the feature's `02-architecture.md` (name, owner service, who may read it);
    the human sets the value in the vault — agents never see or write real secret values.
  - Until the Key Vault INFRA change request is deployed, user-secrets is a **temporary** local fallback; move every value to the vault when it lands.
- Tests: **unit tests only** — xUnit v3 + FluentAssertions/Shouldly + **Moq**, bUnit for Blazor components. No integration/E2E tests, no Testcontainers/Docker, tests never hit Azure (decision 2026-10-04). Only exception: 2 Playwright browser tests in `tests/AIAnimalFind.Web.E2ETests`, skipped unless `E2E_BASE_URL` is set (decision 2026-11-24, front-end expert requirement). DB/middleware behaviour = documented manual checks — run against the Azure SQL dev DB **only when really necessary**, minimal and in one short session (save free allowance, decision 2026-10-05).
- Commands: `dotnet build -warnaserror`, `dotnet test`, `dotnet format --verify-no-changes`.

---

# AI Factory

Features are produced by a pipeline of specialised sub-agents. Artifacts live in
`docs/features/FEAT-XXX-<slug>/` and are the single source of truth between agents.

```
idea ─▶ BA ─▶ [GATE 1: you approve story] ─▶ Architect ─▶ [GATE 2: you approve design]
     ─▶ [if new Azure resources: Azure Infra PLAN ─▶ GATE: you approve ─▶ APPLY] ─▶ Tech Lead (plan) ─▶ Developer ─▶ Tech Lead (code review) ─▶ QA ─▶ Security (pre-merge)
     ─▶ PR in Azure DevOps ─▶ (you merge) ─▶ Security (post-merge) ─▶ Architect SYNC (current-state.md)
```

| Command | What it does |
|---|---|
| `/feature <idea>` | BA → gate → Architect → gate (and optionally continues to build) |
| `/feature FEAT-XXX` | Resume a feature from its current stage |
| `/build FEAT-XXX` | Tech Lead → Dev → Review → QA → Security pre-merge → PR |
| `/post-merge FEAT-XXX` | Post-merge security check on `main` + architect updates `current-state.md` |
| `/infra <need> \| FEAT-XXX \| INFRA-NNN` | Azure Infra agent: Bicep + what-if + cost → **your approval** → deploy |
| `/design audit \| directions \| system <direction> \| review <slice>` | UI designer: audit → 3 directions → **you choose** → design system + page specs → build slices (`docs/design/`) |
| `/sync-architecture` | Architect re-syncs `current-state.md` with `main` on demand (e.g. after manual commits) |
| `/factory-status` | Show all features, stages and architecture-doc freshness |

Rules for the orchestrator (main session):
1. Agents never talk to each other directly — the orchestrator passes artifact **paths**, not contents.
2. Update `docs/features/<id>/status.md` after every stage.
3. Never skip a gate or a security stage. Never push to `main` directly.
   **No Azure resource is created/changed/deleted without the human approving an INFRA change request**
   (`docs/infra/changes/`); only `azure-infra-engineer` deploys; a guard hook forces confirmation on every mutating Azure command.
   **Exception — subscription move (human decision 2026-12-15):** INFRA requests for steps that
   `docs/infra/subscription-migration-runbook.md` prescribes on the NEW subscription may be approved by the orchestrator
   (`approved_by: orchestrator (delegated, runbook)`), when what-if shows only Create or the runbook-prescribed changes
   (lock lift/recreate, federated credentials, RBAC condition, providers). Still to the human: unexpected Modify/Delete or
   PLAN_CHANGED, cost above the plan, anything on the old subscription, secret values, Google OAuth console.
4. Loops are bounded: Review↔Dev max 2, QA↔Dev max 3, Security↔Dev max 2 — then stop and ask the human.
5. Sub-agents cannot ask the user; if they return `OPEN QUESTIONS`, the orchestrator asks with AskUserQuestion.
