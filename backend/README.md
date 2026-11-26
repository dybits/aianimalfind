# AIAnimalFind - the back end

The back end of AIAnimalFind is three services and an API gateway, all on **.NET 10**:

| Part | Project(s) | Hosting model | Database |
|---|---|---|---|
| **Auth** - accounts, sign-in (password, Google), tokens, roles | `src/Services/Auth/Auth.Api`, `Auth.Infrastructure` | ASP.NET Core minimal API | `auth` |
| **Main** - listings, photos, search, matches, reports, contact requests, moderation | `src/Services/Main/Main.Api`, `Main.Application`, `Main.Domain`, `Main.Infrastructure` | ASP.NET Core minimal API | `main` |
| **AiAnalysis** - photo analysis, embeddings, matching | `src/Services/AiAnalysis/AiAnalysis.Functions`, `.Application`, `.Domain`, `.Infrastructure` | Azure Functions, isolated worker | `ai` |
| **API gateway** - one entry point, token check, rate limits, resilience | `src/Gateway/Gateway.Api` | ASP.NET Core + YARP | - |

| Document | What it is |
|---|---|
| [diagrams/layers.svg](diagrams/layers.svg) | The layers of each service and the direction of the dependencies |
| [../architecture/](../architecture/README.md) | The microservice architecture, why the services are split, the deployment diagram |
| [../contracts/](../contracts/README.md) | The API description: OpenAPI 3.0 (validated), Getting Started, a tutorial, the Redoc reference |
| [../db/](../db/README.md) | The database package: schema, data dictionary, test data, roles, views |
| [coverage-summary.md](coverage-summary.md) | The code coverage report summary (ReportGenerator) |

## 1. Framework, database and ORM

| Concern | Choice |
|---|---|
| Server framework | **ASP.NET Core 10** minimal APIs (Auth, Main, gateway); **Azure Functions** isolated worker on .NET 10 (AiAnalysis) |
| Database | **Azure SQL Database** (SQL Server engine), one database per service (`auth`, `main`, `ai`) on one server; locally SQL Server LocalDB. Native `geography` (location) and `VECTOR(1536)` (embeddings) types |
| ORM | **Entity Framework Core 10** with the SQL Server provider (+ NetTopologySuite for `geography`), code-first **migrations** per service (`Persistence/Migrations`), a design-time factory so migrations never read secrets |
| Identity | **ASP.NET Core Identity** on EF Core (Auth), RS256 JWT access tokens with a published key set (JWKS), single-use rotating refresh tokens |
| Validation | **FluentValidation** (request validators per feature) |
| Other | Azure Blob Storage (photos), Azure Key Vault (secrets, Managed Identity / `az login`), OpenTelemetry, Polly resilience in the gateway |

## 2. Layered architecture

![Layers per service](diagrams/layers.svg)

Each service separates **presentation**, **business logic** and **data access**:

| Layer | Main | AiAnalysis | Auth |
|---|---|---|---|
| Presentation | `Main.Api`: endpoints grouped by feature (`Features/Listings`, `Matches`, `Moderation`, ...), OpenAPI, authorization, rate limits, ProblemDetails | `AiAnalysis.Functions`: the triggers only | `Auth.Api/Features/*/…Endpoint.cs` |
| Business logic | `Main.Application`: one handler per use case (`Listings/Create/CreateListingHandler`, `Close`, `Edit`, `Search`, `Matches`, ...), validators, **ports** in `Abstractions/` (`IListingRepository`, `IPhotoStore`, `IOutbox`, `IUnitOfWork`, ...) | `AiAnalysis.Application`: the analysis chain, reconcile, matching, usage guard, ports for the AI models and the store | `Auth.Api/Features/*/…Handler.cs` + validators |
| Domain | `Main.Domain`: the `Listing` aggregate and value objects (`GeoPoint`, `ChipNumber`, `Radius`, `AreaText`, ...) with their invariants, no framework | `AiAnalysis.Domain`: `AiListing`, traits, embeddings, match candidates, no framework | the Identity user (`AppUser`) and entities in `Auth.Infrastructure` |
| Data access | `Main.Infrastructure`: `MainDbContext`, EF repositories (`EfListingRepository`, `EfListingSearch`, ...), Blob store, image processing, outbox | `AiAnalysis.Infrastructure`: EF with `VECTOR` columns, Blob, the model clients | `Auth.Infrastructure`: EF Identity store, token issuing, Google, e-mail |

**Dependencies point inwards** in Main and AiAnalysis (Clean Architecture): `Api -> Application -> Domain`, and
`Infrastructure -> Application` (it implements the ports). The Domain projects reference nothing; the Application projects
reference no EF Core, no ASP.NET Core and no Azure SDK. This is **enforced by unit tests**:
`tests/Main.UnitTests/Architecture/LayeringTests.cs` and `tests/AiAnalysis.UnitTests/Architecture/LayeringTests.cs` fail when a
layer references a wrong one, and check that every port in `Main.Application.Abstractions` has an implementation in
`Main.Infrastructure`.

**Auth** is a smaller service built on ASP.NET Core Identity, whose user model is an EF entity. It uses **three classic tiers
in two projects**: the endpoints and the handlers (vertical slices, one folder per feature in `Auth.Api/Features`), and
`Auth.Infrastructure` with the Identity store, the token services and 36 interfaces the handlers depend on. A separate Domain
project would only wrap the framework's `IdentityUser`; the handlers still depend on interfaces, not on EF Core, and are unit
tested with mocks.

A request through the layers (publishing a listing):

1. `Main.Api` maps `POST /api/listings`, binds the multipart form, requires a signed-in user and the upload rate limit.
2. `CreateListingHandler` (Application) validates the command, checks the quotas, re-encodes the photos, builds the
   `Listing` through `Listing.Create` (Domain, which enforces the rules), stores it through `IListingRepository` and `IPhotoStore`,
   writes the outbox message and commits through `IUnitOfWork` - all interfaces.
3. `Main.Infrastructure` implements those interfaces with EF Core, Blob Storage and SkiaSharp.
4. The handler returns an `OperationResult<T>`; the endpoint turns it into `201 Created` or a ProblemDetails answer.

## 3. SOLID in the code

| Principle | Where you can see it |
|---|---|
| **Single responsibility** | One handler per use case (`CreateListingHandler`, `CloseListingHandler`, `LoginHandler`, `RegisterHandler`, ...), one endpoint class per feature, one validator per request; cross-cutting work in its own class (`PhotoIntake`, `ChipMatchStep`, `DataAccessExceptionHandler`, `ProblemDetailsSetup`) |
| **Open/closed** | New behaviour is added as a new handler, endpoint group, validator or `IExceptionHandler` registered in DI, not by editing a central switch. The ASP.NET Core pipeline is extended through `IExceptionHandler`s (`BadRequestExceptionHandler`, `DataAccessExceptionHandler`) and OpenAPI transformers (`IOpenApiDocumentTransformer`, `IOpenApiOperationTransformer`) |
| **Liskov substitution** | Every port has interchangeable implementations: the EF repositories in production and the mocks/in-memory fakes in the 11,000+ unit tests; `ITraitExtractor`, `IAuthorContextExtractor` and `ITextEmbeddingProvider` in AiAnalysis (the AI model clients) can be replaced without changing the analysis chain |
| **Interface segregation** | Small, role-specific interfaces instead of one big repository: in Main `IListingRepository` (writes) vs `IListingQueries` (reads) vs `IModerationQueries`, `IQuotaCounter`, `IOutbox`, `IUnitOfWork`, `ISequentialIdGenerator`; in Auth `ILoginAttemptGate`, `IAccessTokenIssuer`, `IRefreshTokenService`, `IUserEntryDetacher` |
| **Dependency inversion** | The Application layer defines the ports and depends only on them; Infrastructure implements them; the host wires them in `AddMainApi` / `AddMainInfrastructure`. Time is injected as `TimeProvider` and configuration as `IOptions<T>`, so the business rules have no hidden dependency (and are tested with a fake clock) |

## 4. API description

Every HTTP API publishes an **OpenAPI 3.0** document generated from the code (`/openapi/v1.json`) and an interactive
**Scalar** UI (`/scalar`, Development). Each operation has a summary, a description, request and response examples, every
error status with a ProblemDetails example, and its authorization. The documents pass the Redocly `recommended` lint rules
(unit tests keep them that way). Stored copies, a Getting Started guide, an integration tutorial and an offline Redoc
reference are in [../contracts/](../contracts/README.md). The asynchronous contract Main <-> AiAnalysis is AsyncAPI 3.0.

## 5. Global error handling

All services answer every error in one format, **RFC 9457 ProblemDetails** (`application/problem+json`) with a `traceId`:

| Mechanism | Where | What it does |
|---|---|---|
| `AddProblemDetails` + `UseExceptionHandler` + `UseStatusCodePages` | `Main.Api/Hosting/ProblemDetailsSetup.cs`, `MainApiHostingExtensions.cs`; the same in Auth and the gateway | Any unhandled exception becomes a `500` ProblemDetails without exception text or stack trace; bare status codes (404, 405, 415, ...) get a ProblemDetails body; each body carries the W3C `traceId` |
| `BadRequestExceptionHandler` (`IExceptionHandler`) | Main, Auth | Unreadable JSON or form, wrong content type, too-large body -> `400`/`413`/`415` ProblemDetails that never echo what the caller sent |
| `DataAccessExceptionHandler` (`IExceptionHandler`) | Main | A database outage or timeout -> `503` with `Retry-After`; logs the exception **type** only (a SQL error message names the server) |
| Validation | FluentValidation in every handler | `400` `HttpValidationProblemDetails` with an error code per field (`"latitude": ["latitude.required"]`) |
| Business failures | `OperationResult<T>` / typed results (`Results<Ok<T>, ProblemHttpResult>`) | Expected failures (not found, conflict, limit reached) are values, not exceptions: `404`, `409` with a problem `type` such as `https://aianimalfind.dev/problems/active-listing-limit` |
| Rate limits | ASP.NET Core rate limiter, gateway + services | `429` ProblemDetails with `Retry-After` |
| Gateway | `Gateway.Api` | A service that is down or slow -> `502`/`503`/`504` ProblemDetails (Polly retry for safe requests, timeout, circuit breaker) |
| Cold start (FEAT-019, ADR-0031) | Web, gateway, Auth, Main | Layered timeouts so each layer gives up after the one inside it: database retries (~60-90 s) < gateway attempt 110 s / proxy 115 s < Web 120 s < platform 240 s; token-key (JWKS) fetch 30 s. A write is repeated once only when the gateway did not forward it (`503` upstream-unavailable), so nothing is created twice |
| Start-up | `StartupFailureReporter` | A missing or unsafe setting stops the start with one line naming the key (never its value) and exit code 1 |

## 6. Structured logging

- **JSON logs**: every host uses the JSON console formatter with scopes and UTC timestamps (`Program.cs`), so each entry is a
  JSON object with named properties, ready for Log Analytics / Application Insights.
- **Message templates with named properties, compiled**: every log message is a `[LoggerMessage]` definition with its own
  **event id**, level and template (178 definitions, for example `MainLog.cs`:
  `EventId = 8101, "Listing {ListingId} created by {UserId} with {PhotoCount} photos."`). No string concatenation, no
  allocation when the level is off, and each event can be searched by its id.
- **Correlation**: OpenTelemetry (building block `AIAnimalFind.Observability`) adds traces and metrics; the W3C trace id
  travels Web -> gateway -> Auth/Main -> database and appears in the log scopes and in every ProblemDetails `traceId`, so one
  failed request can be followed through all services. Exported with OTLP (or to the console locally).
- **No personal data or secrets in logs**: logs carry ids, counts, codes and exception types, never e-mail addresses,
  tokens, passwords, microchip numbers or SQL messages. Unit tests check it (`Main.UnitTests/Security/LogHygieneTests.cs`,
  `ChipHygieneTests.cs`, and tests over captured logs with `FakeLogCollector` in 97 test files).

## 7. Deployment

**Status: met.** Since 25 November 2026 the whole system runs in Azure and is reachable by external users:

- **Web site:** https://ca-aianimalfind-web-dev-sdc2.thankfulflower-5e63d238.swedencentral.azurecontainerapps.io
  (the address belongs to the current subscription and changes when the project moves to a new one).
- **Hosting:** Azure Container Apps (consumption plan, ADR-0028): the **gateway** and **Web** have public HTTPS ingress;
  **Auth** and **Main** have internal ingress only and are not reachable from the internet. Every app runs one replica at
  most and scales to zero when idle (the first request after a pause takes about 1-2 minutes while the apps and the
  serverless databases wake up; the services wait for it instead of failing, and the site says the service is waking
  up and reloads the page when it is ready, FEAT-019).
- **Visitor address:** Web calls the gateway on its environment-internal address, and every service trusts forwarded
  headers only from private ranges (at most 3 hops), so per-address rate limits and the audit log see the visitor's
  address, also on a request that wakes an app; a header a caller sends is never trusted (checked live on 25 November 2026).
- **AiAnalysis:** Azure Functions (Flex Consumption), triggered by Event Grid when Main writes a listing document.
- **Data:** Azure SQL Database (free offer), one database per service (`auth`, `main`, `ai`); Blob Storage for photos and
  documents; Key Vault for the few secrets; Azure Communication Services for e-mail.
- **No passwords between services and resources:** every app has its own managed identity with the smallest roles it
  needs (SQL contained users from Entra ID, Key Vault, Blob, ACS, image pull from the registry).
- **Delivery:** `azure-pipelines.yml` builds with warnings as errors, checks formatting, runs the unit tests and the
  vulnerable-package check (and compiles the Bicep templates offline); on `main` it then publishes the four container
  images to Azure Container Registry (workload identity federation, no secret). Continuous deployment of the images
  (what-if, approved apply, tiered rollout with rollback, FEAT-020) is built but switched off by `ContinuousDeployment: 'false'`
  until INFRA-013; see the root README, "Continuous deployment". The infrastructure is Bicep (`infra/`), changed only through approved change
  requests (what-if first): INFRA-007 (e-mail), INFRA-008 (rebuild), INFRA-009 (Event Grid), INFRA-010 (hosting),
  INFRA-011 (internal Web-to-gateway call), INFRA-012 (forwarded-header hop limit).
- **Checked on the live site:** the two Playwright browser tests (`tests/AIAnimalFind.Web.E2ETests`, run with
  `E2E_BASE_URL` set to the address above) pass: registration, sign-in, publishing a lost listing with a photo, finding
  it in the public search, and the phone layout of the publish form.

History: the first Azure for Students subscription was disabled on 28 October 2026 when its credit period ended; the
resources were rebuilt from the same Bicep in a new subscription (runbook `docs/infra/subscription-migration-runbook.md`,
kept outside the repository).

## 8. Unit tests and code coverage

**Unit tests only** (xUnit v3, Shouldly, Moq; no database, no Docker, no Azure): **11,241 tests**, all green. Business logic is
tested through its interfaces with mocks and in-memory fakes and a fake clock.

Coverage is measured by **coverlet** (`coverage.runsettings`) and reported by **ReportGenerator**
(`.config/dotnet-tools.json`). One command produces the HTML report and checks the threshold:

```powershell
pwsh tools/coverage.ps1
```

EF Core migrations and source-generated code (under `obj/`) are excluded: nobody writes or tests them by hand.

| Business logic | Line coverage |
|---|---|
| `Main.Domain` | 95.2 % |
| `Main.Application` | 98.2 % |
| `AiAnalysis.Domain` | 87.9 % |
| `AiAnalysis.Application` | 98.3 % |
| `Auth.Api` (Auth's handlers and endpoints) | 94.9 % |
| **Whole solution** (16 assemblies) | **92.9 % lines, 90.4 % branches** |

The full table per assembly and class: [coverage-summary.md](coverage-summary.md). The script fails when a business-logic
assembly drops below 70 %.
