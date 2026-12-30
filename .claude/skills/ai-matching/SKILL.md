---
name: ai-matching
description: Domain knowledge for the AIAnimalFind AiAnalysis service (Azure Functions) — image embeddings stored in Azure SQL `VECTOR(n)` columns, `VECTOR_DISTANCE` similarity search, hybrid ranking with `geography` distance, date window and species, thresholds, feedback loop and evaluation. Use when designing or implementing anything related to photo analysis or match ranking.
---

# AI matching

Stack (ADR-0003, ADR-0016, ADR-0017, ADR-0018): AiAnalysis owns its own **Azure SQL database `ai`** (schema `ai`, own identity, serverless free
offer) on the shared logical server `sql-aianimalfind-<env>-sdc2`. Embeddings are native **`VECTOR(1536)`** columns (one **text** embedding per listing),
locations are **`geography`** (SRID 4326) holding **only the public grid point** (ADR-0015, ADR-0018). No separate vector database.
Amended by ADR-0026 (author text context step) and ADR-0027 (chip match first, `analysisHold`). ADR-0002 (Service Bus trigger) is superseded.

## Pipeline
1. Main saves the listing and, after commit (outbox + dispatcher), writes the document `listing-state/{listingId:N}.json` (`ListingStateV1`: status, type, species,
   public point, date, photo references, optional `authorText`, optional `analysisHold`) to Blob Storage (ADR-0016). No Service Bus, no `PhotoUploadedV1`.
2. AiAnalysis Function (**Event Grid blob trigger** on `listing-state/{name}`, `Source = EventGrid`): upsert the listing copy (public point only) → per photo, Claude Haiku
   extracts traits (cached by `ChainKey`, ADR-0017) → optional text-only context step over the cleaned author text (cached by `ContextKey`, ADR-0026) → merged traits +
   author facts become one text → `ITextEmbeddingProvider` (Azure OpenAI `text-embedding-3-small`, `VECTOR(1536)`, managed identity) → `ai.ListingEmbeddings`.
   No image embedding is computed. While Main flags a chip match (`analysisHold`, ADR-0027) no new model call is made.
3. Candidate search **in one SQL statement** (see below): hard pre-filters (opposite listing type, **same species**, `Status = Active`, other author, date window,
   `geography` radius R on the public point, same `ModelId`) → exact kNN ordered by `VECTOR_DISTANCE('cosine', ...)` → top-K.
4. Hybrid score (in C#, over the top-K) → threshold → upsert `ai.MatchCandidates`; every listing whose top list changed gets its result document
   `ai-results/matches/{listingId:N}.json` (`ListingMatchesV1`) rewritten. Main reads that document on request (ADR-0018); no message is sent.
5. Re-run when a listing changes or new listings arrive (both directions). Failed or deferred work resumes in the **one** daily timer run (00:15 UTC), which opens the
   database only when a marker blob or an Event Grid dead letter says work is due.

## Data model (database `ai`, schema `ai`)
| Table | Key columns |
|---|---|
| `Listings` (copy of the data from `ListingStateV1`) | `ListingId` (PK), `ListingType` (Lost/Found), `Species`, `Status`, `OccurredOn` (date), `Location` (`geography`, SRID 4326, **public grid point only**, the exact point never reaches AiAnalysis), `AuthorRef` |
| `Photos`, `PhotoSteps`, `ListingTraits`, `ListingTraitColours`, `ListingContexts` | per-photo Claude steps and the merged traits (normalised) |
| `ListingEmbeddings` | `ListingId` (one per listing), `ModelId`, `Vector` **`VECTOR(1536)`** (float32, **N ≤ 1998**) |
| `MatchCandidates` | (`LostListingId`, `FoundListingId`) unique, `Score`, components, reason codes, `ModelId` |
| `ListingWork`, `DailyUsage`, `AuthorCalls` | work leases and usage counters |

- Indexes: filter index on `Listings (Species, ListingType, Status, OccurredOn)`; **spatial index** on
  `Listings.Location` created in a migration with `migrationBuilder.Sql("CREATE SPATIAL INDEX ...")`.
- **No vector index by default** — exact kNN after pre-filters is fine up to ~50,000 candidate vectors (Microsoft
  guidance; covers the diploma). A DiskANN index (`CREATE VECTOR INDEX ... WITH (METRIC = 'cosine', TYPE = 'DiskANN')`,
  queried with `VECTOR_SEARCH`) is added by a raw-SQL migration **only when measurements show the need** (EF Core 10
  cannot create vector indexes; EF Core 11 can).
- Changing the embedding model ⇒ new `ModelId` (and a new column/table if N changes) + backfill; **never compare
  vectors from different models** — every query filters on `ModelId`.
- Keys: EF Core-generated `Guid` keys (sequential for SQL Server), not `Guid.CreateVersion7()` (ADR-0003).

### EF Core 10 mapping
```csharp
// Microsoft.EntityFrameworkCore.SqlServer + ...SqlServer.NetTopologySuite
services.AddDbContext<AiDbContext>(o => o.UseSqlServer(cs, sql =>
{
    sql.UseNetTopologySuite();   // geography column
    sql.EnableRetryOnFailure(); // serverless auto-pause resume (error 40613) + transient faults
}));
// The domain keeps the point and the vector as plain values; value converters map them to `geography` and `vector(1536)`
// (no EF types in Domain). Because of that the match query is raw SQL, not LINQ (ADR-0018 amendment 2).
```

## Candidate query (hybrid pre-filter + vector distance)
Inputs computed in C# from the listing: `@q` (its embedding), `@lat/@lon` (its **public** point), opposite type, species, model, radius and the **date window**
(direction-aware, `MatchRules`, options `MatchingOptions`): for a **Lost** listing dated `L`, Found candidates are dated `[L - 14 d, L + 60 d]`; for a **Found**
listing dated `F`, Lost candidates are dated `[F - 60 d, F + 14 d]`. Defaults: radius 100 km, `TopK` 50, at most 20 stored.

The statement is a **`const string`** in `EfMatchQuery`, run with `Database.SqlQueryRaw` and typed `SqlParameter`s only (vector typed as `SqlDbTypeExtensions.Vector`);
`MatchQuerySqlTests` pins its text. Shape:
```sql
SELECT TOP (@take) l.ListingId, l.OccurredOn,
       VECTOR_DISTANCE('cosine', e.Vector, @q) AS CosineDistance,          -- 0 = identical, 2 = opposite
       l.Location.STDistance(geography::Point(@lat, @lon, 4326)) AS DistanceMetres   -- latitude first in geography::Point
FROM ai.Listings AS l JOIN ai.ListingEmbeddings AS e ON e.ListingId = l.ListingId
WHERE l.Status = 1                                     -- Active
  AND l.ListingType = @oppositeType AND l.Species = @species          -- hard filters
  AND l.OccurredOn BETWEEN @from AND @to AND l.ListingId <> @self AND l.AuthorRef <> @authorRef
  AND e.ModelId = @modelId
  AND l.Location.STDistance(geography::Point(@lat, @lon, 4326)) <= @radiusMetres
ORDER BY CosineDistance;
```
Rules: `TopK` capped in options; radius and window have maxima; don't read vectors back into the app unless needed; parameters only (no string-built SQL —
`FromSql` with interpolation is parameterised, `FromSqlRaw`/`SqlQueryRaw` with concatenation is forbidden).

## Ranking (as built, `MatchRules` / `MatchingOptions`, tune with data)
```
score = 0.70·similarity + 0.20·geo + 0.10·time
similarity = clamp((1 − cosine distance − floor) / (ceiling − floor), 0, 1)   # floor/ceiling in options
geo        = exp(−distance_km / GeoDecayKm)                                    # public points, STDistance metres / 1000
time       = exp(−|days| / decay)   (separate decay for found-after-loss and found-before-loss)
```
- Traits (size, colour, collar, ...) are inside the embedding text, so there is **no separate attributes component**. An equal chip number is decided **live in Main**
  (ADR-0027), never by the AI score. Threshold: a pair is stored from score 0.50.
- Species, listing type, status, other author, radius and window are **hard filters in SQL**; the score only ranks what passed them.
- Weights, thresholds, radius, window, `TopK` live in options (`MatchingOptions`, validated on start), never hard-coded.
- Scoring is a pure class (`HybridScorer`) with no database access, so it is fully unit-testable.
- Show the user the components ("92% look-alike · 1.8 km · 3 days"); distance shown publicly is computed from
  the public (≈300 m grid) point, never the exact one — the exact point does not exist in `ai`.

## Provider
- Embeddings behind `ITextEmbeddingProvider` (exposes `ModelId` and `Dimensions`, ≤ 1998): Azure OpenAI `text-embedding-3-small`, 1536, over the **text of the Claude-extracted
  traits** (ADR-0017); Voyage AI 1024 is the recorded fallback. Trait extraction is Claude Haiku (Anthropic SDK, key `Anthropic--ApiKey` in Key Vault) behind its own interface.
- Retries with backoff, circuit breaker; a failed step is retried by the daily run, the listing stays visible without AI (`analysisState` in the result document).
- Per-day usage counters and per-author call limits in code (`UsageGuard`, `ai.DailyUsage`, `ai.AuthorCalls`) for cost.

## Cost & serverless behaviour
- The `ai` database is a free-offer serverless DB: it auto-pauses when idle (default delay 60 min) and resumes on
  first connection (error 40613 for tens of seconds) — `EnableRetryOnFailure` + `Connect Timeout=60`.
- Only blob events touch the database. The **single** timer, `DailyMaintenance` (00:15 UTC), opens the database **only** when the marker blob or an Event Grid dead
  letter says work is due, so an idle service never wakes it (ADR-0016, ADR-0018). Do not add other timers, schedulers or pollers (they keep it online and burn the 100,000
  free vCore-seconds). Re-matching happens on events, not on a schedule.
- Connection: Entra only — managed identity in Azure (`Authentication=Active Directory Managed Identity`, contained
  user with least privilege on `ai` only), developer identity locally (`Active Directory Default`). No SQL logins.

## Testing (ADR-0006: unit tests only, xUnit v3 + Moq)
- The scorer (`MatchRules`), date-window computation, threshold/dedup logic: unit tests with hand-crafted vectors/components.
- `ITextEmbeddingProvider`, the Claude extractors, repositories and the blob document store are mocked with **Moq**; a fake provider returns
  deterministic vectors.
- The SQL query itself (`VECTOR_DISTANCE`, `STDistance`, spatial index use) is **not** run in unit tests (only its text and parameters are pinned) — verify it with a
  documented manual check against the dev `ai` database (costs free-offer vCore-seconds; keep it short).

## Feedback & evaluation
- Users can mark "not my pet" / "this is my pet" → stored as labels; use to tune weights and build an eval set.
- Offline eval: recall@10 on labelled pairs; track metrics in App Insights (latency, cost per embedding, match rate).
