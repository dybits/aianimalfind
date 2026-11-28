# AIAnimalFind - microservice architecture

AIAnimalFind is a platform for lost and found pets. People publish a listing for a pet they lost or found (photos,
place, date, species), and an AI service looks for likely pairs between lost and found listings.

| Document | What it shows |
|---|---|
| [diagrams/architecture.svg](diagrams/architecture.svg) | The services, the gateway, the databases, the asynchronous flow and the external systems |
| [diagrams/deployment.svg](diagrams/deployment.svg) | Where each part runs: the Azure resources (deployed and planned) and the local setup |
| [../contracts/](../contracts/README.md) | The contracts: OpenAPI 3.0 for Auth and Main, AsyncAPI 3.0 for the AI documents |
| [../db/](../db/README.md) | The database package: schema scripts, data dictionary, test data, access roles |
| [../README.md](../README.md) | How to build, test and run everything, with every setting |

## 1. The services and why they are separate

The system has **three business services**. Web (the user interface) and the API gateway are not business services:
they own no data and no business rule.

| Service | Business capability | Owns | Technology |
|---|---|---|---|
| **Auth** | Identity: who a person is and what they may do | accounts, password hashes, Google links, roles, refresh sessions, the signing key | ASP.NET Core minimal API, database `auth` |
| **Main** | The listings: what was lost or found, where and when, and what people do with it | listings, photos, reports, moderation actions, contact requests, outboxes | ASP.NET Core minimal API, database `main`, Blob Storage |
| **AiAnalysis** | Matching: which found animal may be which lost one | photo descriptions, embeddings (`vector(1536)`), match results, usage counters | Azure Functions (isolated worker), database `ai` |

The boundaries follow the business capabilities, not the technical layers. Each boundary was drawn where the reasons
to change, the load and the risks differ:

- **Auth is separate because identity is a different kind of data with different rules.** It holds the only
  secrets of the system (password hashes, the private signing key) and the most sensitive personal data (e-mail
  addresses). Keeping it apart keeps that data out of the database every other feature touches, and lets Main and the
  gateway check a token **without calling Auth**: Auth publishes its public keys (JWKS), and every token is verified
  locally. Auth changes when sign-in changes (Google sign-in, e-mail verification, account deletion), not when
  listings change.
- **Main is the core domain.** Listings, their life cycle (active, closed, removed by a moderator), search, reports,
  moderation and contact requests all work on the same aggregate, the listing, and need one transaction. Splitting
  them further (for example a separate moderation service) would cut through that transaction and add a distributed
  workflow without a separate team or a separate load to justify it.
- **AiAnalysis is separate because its work is slow, costly and can fail.** One analysis calls two external AI
  APIs and takes seconds; it is billed per call and must be throttled. It runs on a different platform (Functions,
  scaled from zero, triggered by events) and needs a different database feature (the native `vector` type). If it is
  down or slow, people can still publish and search listings: Main does not wait for it.

**Database per service.** Each service has its own database (`auth`, `main`, `ai`) on one Azure SQL server, to save
cost on a student budget. No service reads another service's database. Data another service needs travels through
an API or a document:

| Data | Owner | How others get it |
|---|---|---|
| Who the caller is, their roles | Auth | the signed access token; for staff actions Main asks Auth for the current roles (`GET /api/auth/me`) |
| The state of a listing | Main | the `ListingStateV1` document in Blob Storage (AiAnalysis) |
| Match results | AiAnalysis | the `ListingMatchesV1` document in Blob Storage (Main) |
| "This account was deleted" | Auth | `POST /internal/users/{userId}/erasure` on Main, with a service token |

Main keeps a small local snapshot of each author: the user id and the e-mail address, both taken from the access token
and refreshed on every write by that user, and whether the account was erased. It never reads Auth's database; the
snapshot lets it send contact-request e-mails without calling Auth. When an account is deleted, Main removes the
address and keeps only the id.

## 2. How the parts talk to each other

**Synchronous (HTTPS, JSON).** The browser talks only to Web. Web calls Auth and Main **only through the API
gateway**. Two service-to-service calls are direct and internal: Main reads Auth's public keys and current roles,
and Auth tells Main that an account was deleted. Those internal calls never pass the gateway, and the gateway does not
route `/internal/**`.

**Asynchronous (documents and events).** Main and AiAnalysis never call each other. Main writes the full current state
of a listing as a JSON document to Blob Storage; Event Grid announces the new blob and triggers the AiAnalysis
function; AiAnalysis writes its result as another document (see `contracts/asyncapi/ai-documents.v1.yaml`).

The asynchronous design gives the guarantees a message broker would give, by other means:

| Guarantee | How |
|---|---|
| No change is lost | Transactional outbox: Main saves the change and an outbox row in one database transaction, and a dispatcher publishes from the outbox after the commit and at start-up |
| Delivery at least once | Event Grid retries for 24 hours and then moves the event to a dead-letter container; a daily function replays dead-lettered events |
| Duplicates and wrong order are harmless | The document is the full state with a version number; the reader ignores anything that is not newer |
| No older state overwrites a newer one | Main writes with optimistic concurrency (ETag and the version in the blob metadata) |
| The consumer may be down | The document waits in storage; Main is not affected |

**Why not Azure Service Bus.** The first design (ADR-0002) used a Service Bus queue. It was replaced (ADR-0016)
because AiAnalysis needs the whole state of a listing, including status changes and deletes, not a stream of "photo
uploaded" messages; because the services run locally while the function runs in Azure, so storage was the only place
both sides could reach; and to avoid a separate resource on a 100 USD student credit. Event Grid is the event broker
in this design; the documents in storage are the messages. Service Bus stays in the target picture for later needs
(for example notifications to users).

## 3. Cross-cutting concerns

| Concern | Implementation | Where |
|---|---|---|
| API gateway | YARP reverse proxy: routing, JWT validation and a policy per route (`anonymous`, `authenticated`, `staff`, `admin`), rate limiting per client IP | `src/Gateway/Gateway.Api` |
| Authorization in depth | The gateway does the coarse check; each service keeps its own (owner of a listing, live staff role, verified e-mail, internal service token) | each service |
| Rate limiting | Coarse limits per IP at the gateway; finer limits per endpoint and per user in Auth and Main | gateway, services |
| Resilience | Gateway: retry for reads that found no connection, one circuit breaker per service, an attempt timeout. Services: EF Core retries on transient SQL errors, outboxes with growing back-off for e-mail, listing state and account erasure | gateway, services |
| Health | `/health` (readiness: Auth and Main check their database) and `/alive` (liveness) in Auth, Main and the gateway | each process |
| Logs and correlation id | JSON console logs; every line carries the W3C `TraceId`, which is also the `traceId` of every error answer | each process |
| Distributed tracing | OpenTelemetry in Web, gateway, Auth and Main: HTTP server, HTTP client and SQL spans share one trace id; exported over OTLP when an endpoint is configured. Main passes the `traceparent` into the listing state document | `src/BuildingBlocks/Observability` |
| Secrets | Azure Key Vault only; managed identities wherever a service supports it, so most connections have no secret at all | Auth, AiAnalysis |
| API documentation | OpenAPI 3.0 with Scalar UI in each HTTP service; the files are in `contracts/` | Auth, Main |

## 4. Deployment

The deployment diagram shows two pictures. **In Azure** (one resource group in Sweden Central, created from Bicep in
`infra/` through reviewed change requests) the whole system runs since 25 November 2026: Web, the gateway, Auth and Main
in one Azure Container Apps environment (Web and the gateway with public HTTPS ingress, Auth and Main internal only;
Web calls the gateway on its environment-internal address), the AiAnalysis Function App, the three Azure SQL databases,
Blob Storage, Event Grid, Key Vault, Azure OpenAI, Azure Communication Services, Log Analytics and Application Insights.
The container images are built by the pipeline and stored in Azure Container Registry. Every app scales to zero when
idle, so the first request after a pause takes about 1-2 minutes. **Locally** each process is started with
`dotnet run`, and the databases can be created on SQL Server LocalDB from the scripts in `db/`.

The first (student) subscription was disabled on 28 October 2026 when its credit period ended; the resources were
rebuilt from the same Bicep in a new subscription.

Deployment of new images is built as a gated pipeline (FEAT-020, ADR-0033): what-if, an approved infrastructure apply,
and a two-tier rollout of the four apps with automatic rollback. It is on (`ContinuousDeployment: 'true'`) since its
Azure and Azure DevOps setup (INFRA-013) was applied on 26 November 2026.

## 5. Known limits

Stated plainly, so that nothing above reads as more than it is:

- **AiAnalysis cannot run outside Azure.** Its trigger needs Event Grid; it is covered by unit tests only in this
  version.
- **Account deletion does not reach AiAnalysis yet.** Main records a `ListingErasedV1` outbox row for every listing
  it erases, but nothing publishes it, so AiAnalysis keeps its data about those listings until its own clean-up.
- **The rate-limit counters and the circuit breakers are in memory**, so each holds for one instance only.
- **Main answers 401 instead of 503** when it has never been able to read Auth's keys (Auth down since Main started).
  The gateway already answers 503 in that case; the fix in Main is pending.
- **No dashboard for traces is part of the repository.** The traces are exported over OTLP to any collector (Jaeger,
  the Aspire dashboard, Azure Monitor) or printed to the console with `Telemetry:ConsoleExporter=true`.
