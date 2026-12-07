using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Matching;
using AiAnalysis.Application.Observability;
using AiAnalysis.Domain;
using AIAnimalFind.Contracts.Ai;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AiAnalysis.Application.Projection;

/// <summary>
/// Writes the result document <c>ai-results/matches/{listingId:N}.json</c> of a listing (<see cref="ListingMatchesV1"/>): the analysis state,
/// the notice and the best counterparts (at most <see cref="MatchingOptions.MaxStored"/>, best first). Main reads it for the author. Only codes,
/// ids, a score and a band ever reach the document: no title, no point, no chip, no text.
/// </summary>
public sealed class ResultProjector(
    IAiResultsWriter writer,
    IMatchRepository pairs,
    IOptions<MatchingOptions> options,
    TimeProvider time,
    AiMetrics metrics,
    ILogger<ResultProjector> logger,
    ScoringStamp? stamp = null)
{
    /// <summary>Builds the document of a listing without matches (pure apart from the clock).</summary>
    public ListingMatchesV1 Build(AiListing listing) => Build(listing, [], null);

    /// <summary>Builds the document of a listing with its pairs (pure apart from the clock).</summary>
    public ListingMatchesV1 Build(AiListing listing, IReadOnlyList<MatchCandidate> listingPairs, string? scoring = null)
    {
        ArgumentNullException.ThrowIfNull(listing);

        return Document(
            listing.ListingId,
            listing.SourceVersion,
            listing.Embedding?.ModelId,
            listing.AnalysisState,
            listing.Notice,
            listingPairs,
            scoring);
    }

    /// <summary>Writes the document of the listing, with the best pairs it has now.</summary>
    public async Task WriteAsync(AiListing listing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listing);

        var top = await pairs.GetTopPairsAsync([listing.ListingId], options.Value.MaxStored, cancellationToken);
        await writer.WriteMatchesAsync(Build(listing, top.TryGetValue(listing.ListingId, out var own) ? own : [], await CurrentScoringAsync(cancellationToken)), cancellationToken);
    }

    /// <summary>
    /// Rewrites the documents of the counterparts whose pairs changed. At most <see cref="MatchingOptions.MaxCounterpartRewrites"/> per call (the
    /// rest heal at their next cycle, logged with the count). Counterparts that are not Active or have no row are skipped: their documents were
    /// deleted when they were hidden.
    /// </summary>
    public async Task WriteCounterpartsAsync(IReadOnlyList<Guid> counterparts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(counterparts);

        if (counterparts.Count == 0)
        {
            return;
        }

        var settings = options.Value;
        var ids = counterparts.Distinct().ToList();
        if (ids.Count > settings.MaxCounterpartRewrites)
        {
            AiLog.CounterpartRewriteCapped(logger, ids.Count, settings.MaxCounterpartRewrites);
            ids = [.. ids.Take(settings.MaxCounterpartRewrites)];
        }

        await RewriteAsync(ids, cancellationToken);
    }

    /// <summary>
    /// Rewrites the documents of <b>all</b> the counterparts, in chunks of <see cref="MatchingOptions.MaxCounterpartRewrites"/> (account erasure,
    /// ADR-0038: no id of an erased listing may stay in another listing's document, so nothing is left to "heal at the next cycle"). Same rules as
    /// <see cref="WriteCounterpartsAsync"/> otherwise.
    /// </summary>
    public async Task WriteCounterpartsUncappedAsync(IReadOnlyList<Guid> counterparts, CancellationToken cancellationToken, Guid? excluding = null)
    {
        ArgumentNullException.ThrowIfNull(counterparts);

        foreach (var chunk in counterparts.Distinct().Chunk(options.Value.MaxCounterpartRewrites))
        {
            await RewriteAsync(chunk, cancellationToken, excluding);
        }
    }

    private async Task<string?> CurrentScoringAsync(CancellationToken cancellationToken) => stamp is null ? null : await stamp.CurrentAsync(cancellationToken);

    private async Task RewriteAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken, Guid? excluding = null)
    {
        var settings = options.Value;
        var rows = (await pairs.GetProjectionRowsAsync(ids, cancellationToken)).Where(row => row.Status == AiListingStatus.Active).ToList();
        if (rows.Count == 0)
        {
            return;
        }

        var scoring = await CurrentScoringAsync(cancellationToken);
        var top = await pairs.GetTopPairsAsync([.. rows.Select(row => row.ListingId)], settings.MaxStored, cancellationToken);
        foreach (var row in rows)
        {
            IReadOnlyList<MatchCandidate> own = top.TryGetValue(row.ListingId, out var found) ? found : [];
            if (excluding is { } erased)
            {
                // Erasure: the pair with the erased listing still exists (it is deleted last, so a failed run can be repeated), but must not be written.
                own = [.. own.Where(pair => pair.CounterpartOf(row.ListingId) != erased)];
            }

            var document = Document(row.ListingId, row.SourceVersion, row.EmbeddingModelId, row.AnalysisState, row.Notice, own, scoring);
            await writer.WriteMatchesAsync(document, cancellationToken);
        }

        metrics.DocumentsRewritten(rows.Count);
    }

    private ListingMatchesV1 Document(Guid listingId, long sourceVersion, string? modelId, AnalysisState state, ListingNotice notice, IReadOnlyList<MatchCandidate> listingPairs, string? scoring = null)
    {
        var items = listingPairs
            .OrderByDescending(pair => pair.Score)
            .ThenBy(pair => pair.CounterpartOf(listingId))
            .Take(options.Value.MaxStored)
            .Select(pair => new ListingMatchItemV1(
                pair.CounterpartOf(listingId),
                (double)pair.Score,
                DistanceBand.Of(pair.DistanceMetres),
                Math.Abs((int)pair.DaysApart),
                ReasonCodes.FromMask(pair.ReasonMask)))
            .ToList();

        return new ListingMatchesV1
        {
            SchemaVersion = ListingMatchesV1.CurrentSchemaVersion,
            ListingId = listingId,
            SourceVersion = sourceVersion,
            ComputedAt = time.GetUtcNow(),
            ModelId = modelId,
            AnalysisState = state.ToString(),
            Notice = notice == ListingNotice.None ? null : notice.ToString(),
            Matches = items,
            Recomputed = RecomputeScope.IsActive,
            Scoring = scoring,
        };
    }
}
