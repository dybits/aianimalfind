using System.Diagnostics;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Chain;
using AiAnalysis.Application.Observability;
using AiAnalysis.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AiAnalysis.Application.Matching;

/// <summary>The outcome of one matching run.</summary>
/// <param name="AffectedCounterparts">The listings whose result document is rewritten: first those whose pair was added, removed or changed, then the counterparts of the other current pairs (a failed earlier write is repaired).</param>
/// <param name="Candidates">How many candidates the query returned.</param>
/// <param name="Stored">How many pairs were inserted or changed.</param>
/// <param name="Deleted">How many pairs were deleted.</param>
/// <param name="Penalised">How many of the kept pairs were lowered by a trait conflict.</param>
public sealed record MatchRunResult(IReadOnlyList<Guid> AffectedCounterparts, int Candidates, int Stored, int Deleted, int Penalised = 0)
{
    public static MatchRunResult Nothing { get; } = new([], 0, 0, 0);
}

/// <summary>
/// The vector matching of one listing (FEAT-017, ADR-0018 as amended): query the candidates, score them, keep what reaches the threshold, store the
/// pairs and say which counterparts' documents changed. It is SQL only (no model call) and idempotent: an unchanged result writes no pair (D6) and only re-sends the full-state documents of its counterparts. A
/// listing that is not Active, has no embedding or an embedding of another model has no pairs: its stored pairs are deleted and nothing is queried.
/// A failing query propagates (the trigger is retried); no pair is changed then.
/// </summary>
public sealed class MatchingRunner(
    IMatchQuery query,
    IMatchRepository pairs,
    IMatchTraitSource traits,
    ITextEmbeddingProvider embeddings,
    IOptions<MatchingOptions> options,
    TimeProvider time,
    AiMetrics metrics,
    ILogger<MatchingRunner> logger)
{
    public async Task<MatchRunResult> RunAsync(AiListing listing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listing);

        var started = Stopwatch.GetTimestamp();
        var existing = await pairs.GetPairsOfAsync(listing.ListingId, cancellationToken);

        var embedding = listing.Embedding;
        if (listing.Status != AiListingStatus.Active || embedding is null || embedding.ModelId != EmbeddingText.EmbeddingId(embeddings.ModelId))
        {
            var result = await DropAllAsync(listing, existing, cancellationToken);
            Record(listing, result, started);
            return result;
        }

        var settings = options.Value;
        var rows = await query.GetCandidatesAsync(MatchQuery.For(listing, settings), cancellationToken);
        var now = time.GetUtcNow();
        var traitsById = rows.Count == 0 ? new Dictionary<Guid, ConflictTraits>() : await ReadTraitsAsync(listing.ListingId, rows, cancellationToken);
        var ownTraits = traitsById.GetValueOrDefault(listing.ListingId, ConflictTraits.None);

        var fresh = new List<MatchCandidate>();
        var conflicts = new List<TraitConflict>();
        foreach (var row in rows)
        {
            var days = listing.ListingType == ListingKind.Lost ? row.OccurredOn.DayNumber - listing.OccurredOn.DayNumber : listing.OccurredOn.DayNumber - row.OccurredOn.DayNumber;
            var conflict = TraitConflicts.Evaluate(ownTraits, traitsById.GetValueOrDefault(row.ListingId, ConflictTraits.None), settings);
            var parts = HybridScorer.Score(row.CosineDistance, row.DistanceMetres, days, settings, conflict);
            if (!HybridScorer.IsStored(parts.Score, settings))
            {
                continue;
            }

            var reasons = ReasonCodes.Of(parts, row.DistanceMetres, days);
            conflicts.Add(parts.Conflict);
            var (lost, found) = listing.ListingType == ListingKind.Lost ? (listing.ListingId, row.ListingId) : (row.ListingId, listing.ListingId);
            fresh.Add(new MatchCandidate(
                lost,
                found,
                (decimal)parts.Score,
                Math.Round((decimal)parts.Similarity, 3),
                (int)Math.Round(row.DistanceMetres),
                days,
                ReasonCodes.ToMask(reasons),
                embedding.ModelId,
                now));
        }

        var kept = fresh
            .OrderByDescending(pair => pair.Score)
            .ThenBy(pair => pair.CounterpartOf(listing.ListingId))
            .Take(settings.MaxStored)
            .ToList();

        var affected = new HashSet<Guid>();
        var toWrite = new List<MatchCandidate>();
        var current = existing.ToDictionary(pair => (pair.LostListingId, pair.FoundListingId));
        foreach (var pair in kept)
        {
            if (!current.TryGetValue((pair.LostListingId, pair.FoundListingId), out var old) || !old.SameResult(pair))
            {
                toWrite.Add(pair);
                affected.Add(pair.CounterpartOf(listing.ListingId));
            }
        }

        var keptKeys = kept.Select(pair => (pair.LostListingId, pair.FoundListingId)).ToHashSet();
        var stale = existing.Where(pair => !keptKeys.Contains((pair.LostListingId, pair.FoundListingId))).ToList();
        foreach (var pair in stale)
        {
            affected.Add(pair.CounterpartOf(listing.ListingId));
        }

        await pairs.UpsertAsync(toWrite, cancellationToken);
        await pairs.DeleteAsync([.. stale.Select(pair => (pair.LostListingId, pair.FoundListingId))], cancellationToken);

        // Documents are full-state and idempotent, so every counterpart of the listing's current pairs (kept and stale) is rewritten, not only the
        // ones whose pair changed: when an earlier write of a counterpart document failed, the retried trigger sees unchanged pairs and would
        // otherwise never repair it. The changed ones come first, so the cap per run (MaxCounterpartRewrites) drops unchanged ones first.
        var unchanged = kept.Select(pair => pair.CounterpartOf(listing.ListingId)).Where(id => !affected.Contains(id)).Distinct().Order();
        var penalised = conflicts.Count(conflict => conflict.Any);
        metrics.TraitConflict("colour", conflicts.Count(conflict => conflict.Colour));
        metrics.TraitConflict("size", conflicts.Count(conflict => conflict.Size));
        var outcome = new MatchRunResult([.. affected.Order(), .. unchanged], rows.Count, toWrite.Count, stale.Count, penalised);
        Record(listing, outcome, started);
        return outcome;
    }

    private async Task<IReadOnlyDictionary<Guid, ConflictTraits>> ReadTraitsAsync(Guid listingId, IReadOnlyList<MatchCandidateRow> rows, CancellationToken cancellationToken)
    {
        var ids = new List<Guid>(rows.Count + 1) { listingId };
        ids.AddRange(rows.Select(row => row.ListingId));
        return await traits.GetAsync(ids, cancellationToken);
    }

    private async Task<MatchRunResult> DropAllAsync(AiListing listing, IReadOnlyList<MatchCandidate> existing, CancellationToken cancellationToken)
    {
        if (existing.Count == 0)
        {
            return MatchRunResult.Nothing;
        }

        var counterparts = await pairs.DeletePairsOfAsync(listing.ListingId, cancellationToken);
        return new MatchRunResult([.. counterparts.Distinct().Order()], 0, 0, existing.Count);
    }

    private void Record(AiListing listing, MatchRunResult result, long started)
    {
        var elapsed = Stopwatch.GetElapsedTime(started);
        metrics.MatchRun(elapsed.TotalMilliseconds);
        metrics.PairsStored(result.Stored);
        metrics.PairsDeleted(result.Deleted);
        AiLog.MatchingDone(logger, listing.ListingId, result.Candidates, result.Stored, result.Deleted, result.Penalised, (long)elapsed.TotalMilliseconds);
    }
}
