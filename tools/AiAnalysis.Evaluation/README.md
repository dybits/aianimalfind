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
