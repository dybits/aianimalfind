---
name: dotnet-conventions
description: Coding conventions for AIAnimalFind — .NET 10 / C# 14, ASP.NET Core minimal APIs, EF Core 10 + Azure SQL (SQL Server provider), Blazor Web App, Azure SDKs (no Aspire). Use whenever writing or reviewing C# or Razor code.
---

# .NET conventions

## Solution
- `Directory.Build.props`: `net10.0`, `<Nullable>enable`, `<TreatWarningsAsErrors>true`, `<ImplicitUsings>enable`, analyzers on.
- `Directory.Packages.props` (central package management). `.editorconfig` enforced via `dotnet format`.
- **No .NET Aspire** (ADR-0004): each service runs with `dotnet run`. Startup validates required config and fails naming only the missing key.
- **Secrets = Azure Key Vault, locally and in Azure** (CLAUDE.md, ADR-0007, **ADR-0008 conventions**): the vault is
  loaded first in `Program.cs` via the service's `AddXxxKeyVault()` (Key Vault configuration provider behind `KeyVault:Uri`,
  explicit `ChainedTokenCredential` per ADR-0008 / FEAT-002 §2.5: `AzureCliCredential` in Development, + `ManagedIdentityCredential` (system-assigned) elsewhere — **never `DefaultAzureCredential`** (it can be redirected by `AZURE_TOKEN_CREDENTIALS`)),
  an **allow-list** `KeyVaultSecretManager` (only the service's secret names), an exclusive-source guard (a secret key
  from env/appsettings/CLI fails startup), no reload, fail closed with one stderr line naming only the key.
  Secret `Section--Key` ⇒ config `Section:Key`, so Options classes don't know where a value comes from.
  Vault access sits behind a connector interface so unit tests mock it (Moq); Unit tests never set `KeyVault:Uri` (in-memory config). Mark secret Options properties in XML docs ("Secret — Key Vault. Never log it.").

## Per service — Clean Architecture
```
X.Domain          entities, value objects, domain events, no dependencies
X.Application     use cases (handlers), validators, interfaces (ports)
X.Infrastructure  EF Core DbContext, repositories, Blob documents, AI clients (adapters); Service Bus only if a feature adds it
X.Api             minimal API endpoints, DI composition, auth
```
- Endpoints grouped per feature: `app.MapGroup("/api/listings").WithTags("Listings").RequireAuthorization()`.
  Return `TypedResults`/`Results<Ok<T>, NotFound, ValidationProblem>`. Errors = `ProblemDetails`.
- Validation: FluentValidation in Application; reject early. DTOs are `record`s; never expose entities.
- Use `TimeProvider` (not `DateTime.Now`), `CancellationToken` everywhere, `ILogger<T>` with structured templates — **no PII**.
- Options pattern + `ValidateOnStart()` for config. Secrets only from Key Vault (above) — never in appsettings, code or user-secrets (user-secrets only as a temporary fallback until the vault exists).
- IDs: EF Core sequential GUIDs (`ValueGeneratedOnAdd`, SQL Server `NEWSEQUENTIALID`-style generator) — **not** `Guid.CreateVersion7()` (does not sort sequentially in SQL Server, ADR-0003). Money/time zone: store UTC (`DateTimeOffset`).

## EF Core / Azure SQL
- One DbContext per service, own schema. Migrations in Infrastructure; name = EF default timestamp + `<What>` (e.g. `20261004203705_InitialAuthSchema`); history table in the service schema.
- `AsNoTracking()` for reads, projections to DTOs, pagination (keyset preferred), indexes declared in config.
- Azure SQL serverless (ADR-0003): `UseSqlServer(..., o => o.EnableRetryOnFailure())` (auto-pause resume). Connection uses `Authentication=Active Directory Default` locally and `Active Directory Managed Identity` when hosted (enforced by `HostedConfigurationGuard`, ADR-0028); Entra-only, no SQL passwords. Vectors: native `VECTOR(n)` + `VECTOR_DISTANCE('cosine', ...)` via EF Core 10 SQL Server vector support. Location: `geography` via NetTopologySuite (`UseNetTopologySuite()`), spatial index. Tests: unit tests only with Moq (ADR-0006).
- Outbox table for integration events (or MassTransit/Wolverine outbox if adopted by ADR).

## OpenAPI (diploma criterion — mandatory)
- `builder.Services.AddOpenApi(o => o.OpenApiVersion = Microsoft.OpenApi.OpenApiSpecVersion.OpenApi3_0);`
  `app.MapOpenApi(); app.MapScalarApiReference();` (Scalar.AspNetCore). Prod: behind `Admin` policy or disabled.
- Every endpoint: `.WithName()`, `.WithSummary()`, `.WithDescription()`, `.Produces<T>()`/`TypedResults` for all
  status codes incl. `ProblemDetails`, request/response examples, tags per feature, JWT bearer security scheme.
- XML doc comments on DTOs; `GenerateDocumentationFile=true`.

## Azure Functions (AiAnalysis)
- .NET 10 **isolated worker**, **Event Grid blob trigger** `[BlobTrigger("listing-state/{name}", Source = BlobTriggerSource.EventGrid, Connection = "StateStorage")]` with an
  identity-based connection (ADR-0016). Blob read/write via `BlobServiceClient` + the explicit credential chain of the service (`AzureCredentialFactory`), not `DefaultAzureCredential`.
- Thin function → Application handler (same Clean Architecture). Idempotent by lease row and cache keys (`ChainKey`, `ContextKey`); throw to retry; Event Grid dead letters go to their own storage account.
- Results are written as documents (`ai-results/matches|flags/{id}.json`), not sent as messages. Use `host.json` `maxDegreeOfParallelism` (blob) to protect AI quota.
- The only timer is the marker-guarded `DailyMaintenance` (00:15 UTC); do not add others (they keep the serverless database awake, ADR-0016/0018).

## Messaging
- Contracts in `BuildingBlocks/Contracts`, suffix `V1`. Main ↔ AiAnalysis use versioned JSON **documents** in Blob Storage, one writer per container (ADR-0016); no Service Bus resource exists today.
  Consumers idempotent (lease rows, cache keys; processed-id store if a queue is ever added).

## Blazor
- Components small, `@rendermode` explicit. Admin under `/admin`, protected by `[Authorize(Policy="Moderator")]` AND server-side API policies.
- Forms: `EditForm` + validation; accessible labels; no business logic in `.razor` — call typed HTTP clients.
- Images: thumbnails via Blob SAS URLs with short expiry; `loading="lazy"`.

## Git
- Branch `feature/FEAT-XXX-slug`; commits `FEAT-XXX: <imperative summary>`; small commits; PR to `main` only.
