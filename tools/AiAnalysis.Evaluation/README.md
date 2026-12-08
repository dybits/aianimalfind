# AiAnalysis.Evaluation

An offline tool that measures how well the vector matching ranks the true counterpart of a lost or found animal (FEAT-017, US-12).
It is **not part of the product**: no service references it, it is not packed or deployed, it reads no Azure resource and opens no
network connection. It uses the same pure code as the service (`CandidateFilter`, `HybridScorer`, `MatchBound`), so a number it
prints is the number the service would produce for the same listings. Only the cosine distance is computed in C# instead of by
`VECTOR_DISTANCE('cosine')`.

## Run on the synthetic set (no data needed)

```
dotnet run --project tools/AiAnalysis.Evaluation -- --synthetic 100 --seed 1
```

`--synthetic <pairs>` (1 to 5000) generates `n` true pairs, each with a hard negative: a Found listing whose picture is closer to the
Lost one than the true counterpart's, but that is far away and weeks later. The same `--seed` gives the same set. The output compares
the two built-in variants:

| variant | meaning |
|---|---|
| `similarity-only` | the mildest valid losses (2 % per 15 km, 2 % per 14 days, 60-day half life before the loss): the picture decides, distance and time only break ties |
| `full` | the formula of the service with its defaults: appearance x distance factor (8 % per 15 km) x time factor (7 % per 14 days after, halving every 7 days before) |

Columns: `queries` (Lost listings with a labelled counterpart), `recall@1/5/10` (share of queries whose true counterpart is in the top 1/5/10),
`MRR` (mean of 1/rank). A true counterpart that the hard filters remove (other species, same author, a score below the stored minimum) counts
as "never found". There is no fixed radius or date window any more, only the derived search bound.

More options:

- `--variant settings.json` adds a custom variant named after the file. Members are those of `MatchingOptions` in camelCase, for example
  `{ "distanceLossPerStep": 0.05, "storedMinScore": 0.1 }`. Anything not given keeps the default; an unknown member or
  settings that fail the service's validation are refused.
- `--csv out.csv` also writes the table as CSV.
- Exit code 0 on success, 2 on bad input (one `Error:` line, no stack trace).

## The labelled-set format

```json
{
  "listings": [
    { "id": "11111111-1111-1111-1111-111111111111", "type": "Lost",  "species": "Dog", "occurredOn": "2026-05-01",
      "lat": 54.7, "lon": 25.3, "authorRef": "any-opaque-text", "vector": [0.12, -0.03, 0.88] },
    { "id": "22222222-2222-2222-2222-222222222222", "type": "Found", "species": "Dog", "occurredOn": "2026-05-02",
      "lat": 54.71, "lon": 25.31, "authorRef": "another-opaque-text", "vector": [0.10, -0.01, 0.90] }
  ],
  "pairs": [ { "lostId": "11111111-1111-1111-1111-111111111111", "foundId": "22222222-2222-2222-2222-222222222222" } ]
}
```

`type` is `Lost` or `Found`; `species` is `Dog`, `Cat`, `Bird` or `Other`; the point is the **public** (grid) point, never an exact one; all
vectors have the same length. The loader is strict: every pair id must exist, a pair must be a Lost and then a Found listing, ids are unique,
numbers are finite, and an unknown member is refused. Members whose name looks like personal data (e-mail, phone, name, chip, address,
contact, title, description) are refused with a message that does not repeat the value.

## Export of the real set (when Azure is back)

Run this against the dev `ai` database with the seeded listings only (the 10 seeded pairs; no real users), then add the `pairs` array by hand
from the seed list. The result holds ids, the public point, the date, an opaque author reference and the vector: no personal data.

```sql
SELECT l.ListingId                                   AS id,
       CASE l.ListingType WHEN 1 THEN 'Lost' ELSE 'Found' END AS type,
       CASE l.Species WHEN 1 THEN 'Dog' WHEN 2 THEN 'Cat' WHEN 3 THEN 'Bird' ELSE 'Other' END AS species,
       CONVERT(varchar(10), l.OccurredOn, 23)        AS occurredOn,
       l.Location.Lat                                AS lat,
       l.Location.Long                               AS lon,
       CONVERT(varchar(64), l.AuthorRef, 2)          AS authorRef,
       CAST(e.Vector AS nvarchar(max))               AS vector
FROM ai.Listings AS l
JOIN ai.ListingEmbeddings AS e ON e.ListingId = l.ListingId
WHERE l.Status = 1
  AND l.ListingId IN (/* the ids of the seeded listings */);
```

`vector` comes out as a JSON array text (`[0.1, ...]`). Success of the live check (manual check M-17.5 in `docs/deploy-backlog.md`): the true
counterpart is in the top 5 for at least 7 of the 10 seeded pairs with the `full` variant.

## K1 calibration (FEAT-032, ADR-0042)

The K1 data is 20 true Lost/Found pairs and 10 distractor Found listings (dogs, Vilnius, 0 to 8 days apart), published as test listings. The
calibration chooses the similarity floor and ceiling of `MatchingOptions` for **one embedding text and one model**; a new text or a new model
needs a new calibration. Nothing here runs against Azure except the two read-only steps below, and the K1 files stay **outside the
repository** (`Diplom/Thesis/k1/`): the export holds ids, the public points and the vectors of test listings.

### 1. One read-only export of the K1 listings (L1, SELECT only)

`k1-export.json` is the result of this query on the dev `ai` database, run as the developer (Entra, `az login`; no SQL password, no write). Replace
the id list with the ids of `Diplom/Thesis/k1/listings.json` and of the reported Lost listing (`<reported-lost-listing-id>`, taken from the feature's local status notes).

```sql
SELECT l.ListingId                                   AS id,
       l.ListingType                                 AS listingType,
       l.Species                                     AS species,
       CONVERT(varchar(10), l.OccurredOn, 23)        AS occurredOn,
       l.Location.Lat                                AS lat,
       l.Location.Long                               AS lon,
       CONVERT(varchar(64), l.AuthorRef, 2)          AS authorRef,
       t.DetectedSpecies                             AS detectedSpecies,
       t.SpeciesConfidence                           AS speciesConfidence,
       t.BreedGuess                                  AS breedGuess,
       t.BreedConfidence                             AS breedConfidence,
       t.Size                                        AS size,
       t.SizeConfidence                              AS sizeConfidence,
       t.Collar                                      AS collar,
       t.CollarDescription                           AS collarDescription,
       t.CollarConfidence                            AS collarConfidence,
       t.Markings                                    AS markings,
       t.MarkingsConfidence                          AS markingsConfidence,
       t.Description                                 AS description,
       CONVERT(varchar(64), t.TraitsHash, 2)         AS traitsHash,
       c.AuthorFacts                                 AS authorFacts,
       (SELECT k.Ordinal AS ordinal, k.Colour AS colour, k.Confidence AS confidence, k.IsAlternative AS isAlternative
          FROM ai.ListingTraitColours AS k WHERE k.ListingId = l.ListingId ORDER BY k.Ordinal FOR JSON PATH) AS colours
FROM ai.Listings AS l
LEFT JOIN ai.ListingTraits   AS t ON t.ListingId = l.ListingId
LEFT JOIN ai.ListingContexts AS c ON c.ListingId = l.ListingId AND c.Outcome = 1   -- only a usable fact string enters the embedding text
WHERE l.ListingId IN (/* the 50 K1 ids and the reported Lost id */)
ORDER BY l.ListingId
FOR JSON PATH, INCLUDE_NULL_VALUES;
```

It reads no vector: the embedding text is rebuilt from the traits, and the tool checks that the rebuilt text of the labelled variant has exactly the hash
the service stored (`traitsHash`), so the rebuild is trusted before any embedding is paid for. (`go-sqlcmd`: `sqlcmd -S <server> -d ai --authentication-method ActiveDirectoryAzCli -i query.sql`.)

### 2. Embed the K1 listings with the branch's own text (L2, about 51 calls per variant)

```
dotnet run --project tools/AiAnalysis.EmbeddingExperiment -- --export k1-export.json --k1 listings.json --label v1 --dry-run
dotnet run --project tools/AiAnalysis.EmbeddingExperiment -- --export k1-export.json --k1 listings.json --label v1     --endpoint https://<account>.openai.azure.com/ --deployment text-embedding-3-small     --reported-lost <reported-lost-guid> --reported-found D8 --show-text P1L     --out k1-set-v1.json --fixture-out tests/AiAnalysis.UnitTests/Matching/Fixtures/k1-calibration.json
```

`--dry-run` makes no embedding call: it only builds the texts and compares their hashes. The embedding call is signed in with `AzureCliCredential`
(`az login`): no key, no Key Vault, no secret. The text is made by the branch's own `EmbeddingText.Build`, so the evaluated text is exactly the shipped text.
`k1-set-vN.json` holds the vectors and traits (outside the repository); the fixture holds only labels, cosines, metres, days and the trait words.

### 3. Report and calibration (offline, deterministic)

```
dotnet run --project tools/AiAnalysis.Evaluation -- --set k1-set-v1.json --calibrate --variant-out tools/AiAnalysis.Evaluation/variants/text-v1.json --csv grid-v1.csv
dotnet run --project tools/AiAnalysis.Evaluation -- --fixture tests/AiAnalysis.UnitTests/Matching/Fixtures/k1-calibration.json --report --variant tools/AiAnalysis.Evaluation/variants/text-v1.json
```

`--report` prints the old scale (floor 0.30, ceiling 0.90, no penalty), an optional `--variant` row and, with `--calibrate`, the chosen row: AUC and gap of the
cosines, top-5 hit rate (cosine only and full score), true pairs shown at 80 percent or more, the tiers of true and unrelated pairs, the reported pair, penalised pair
counts and the criteria C1 to C7 of the architecture (8.2). `--calibrate` searches floor 0.70 to 0.85 x ceiling 0.90 to 0.97 (step 0.01), then
`MinConflictConfidence` in 0.7, 0.8, 0.9. Exit code 3 means no grid point meets C1 to C7: nothing is chosen and the table is printed. The same input always
gives the same output (no randomness, fixed order). `--variant-out` writes the chosen point as a `--variant` file; `--fixture-out` (with `--set`) writes the fixture.

