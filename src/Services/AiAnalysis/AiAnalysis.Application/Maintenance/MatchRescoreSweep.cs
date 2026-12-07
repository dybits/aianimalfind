using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Chain;
using AiAnalysis.Application.Matching;
using AiAnalysis.Application.Observability;
using AiAnalysis.Application.Projection;
using AiAnalysis.Application.Reconcile;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AiAnalysis.Application.Maintenance;

/// <summary>
/// The rescoring sweep of the daily run (FEAT-032, ADR-0042). It is due when the scoring fingerprint (settings, text version, embedding id) differs
/// from the one recorded in <c>ai-control/match-scoring.json</c> - a storage-only check, so an idle service never opens the database. It then
/// visits the Active listings in id order, within <see cref="MatchingOptions.RescoreBudget"/>, and records progress every 20 listings:
/// <list type="number">
/// <item>phase 1, only for listings whose stored embedding id is not the current one: the chain runner (cached steps, one embedding call; no model call
/// of the language model when every step is cached);</item>
/// <item>phase 2: the matching (SQL only) and the result documents of every Active listing with a current embedding, under the listing lease.</item>
/// </list>
/// Every document is written with <c>recomputed = true</c> so Main sends no e-mail for it. A failure keeps the sweep open (the cursor stops before the
/// first failed listing) and the next daily run continues; the fingerprint is recorded only when both phases finished without a failure.
/// </summary>
public sealed class MatchRescoreSweep(
    IScoringControlStore control,
    IAiRepository repository,
    AnalysisChainRunner runner,
    MatchingRunner matcher,
    ResultProjector projector,
    ErasureGuard erasureGuard,
    ITextEmbeddingProvider embeddings,
    IOptions<MatchingOptions> matching,
    IOptions<AiOptions> ai,
    TimeProvider time,
    AiMetrics metrics,
    ILogger<MatchRescoreSweep> logger)
{
    /// <summary>The cursor is persisted after this many listings.</summary>
    internal const int PageSize = 20;

    /// <summary>Whether a sweep is due. Reads the control blob only (the database is not opened).</summary>
    public async Task<bool> IsDueAsync(CancellationToken cancellationToken)
    {
        var state = await control.ReadAsync(cancellationToken);
        return state is not { Completed: true } || state.Fingerprint != CurrentFingerprint();
    }

    /// <summary>A listing that fails this many times for one scoring fingerprint is skipped from then on, so the sweep can finish.</summary>
    internal const int MaxFailuresPerListing = 3;

    /// <summary>Runs the sweep when it is due, until it is finished or the budget is used up.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var embeddingId = EmbeddingText.EmbeddingId(embeddings.ModelId);
        var fingerprint = ScoringFingerprint.Compute(matching.Value, embeddingId);
        var stored = await control.ReadAsync(cancellationToken);
        if (stored is { Completed: true } && stored.Fingerprint == fingerprint)
        {
            return;
        }

        var state = stored is { } resumed && resumed.Fingerprint == fingerprint
            ? resumed
            : new ScoringControlState(fingerprint, 1, null, false, time.GetUtcNow());
        AiLog.RescoreStarted(logger, fingerprint, state.Phase, state.Cursor);

        var failures = new Dictionary<Guid, int>(state.Failed ?? new Dictionary<Guid, int>());
        var phase1Open = state.Phase1Open;
        var phase1Cursor = state.Phase1Cursor;
        var progress = new Progress();
        var budget = matching.Value.RescoreBudget;
        var started = time.GetTimestamp();
        var outcome = "completed";
        var lastPhase = state.Phase;

        // A phase 1 that ended with a failed listing is taken up again first; phase 2 then starts from the beginning (it is idempotent).
        var firstPhase = phase1Open ? 1 : state.Phase;
        var firstCursor = phase1Open ? phase1Cursor : state.Cursor;

        async Task SaveAsync(int phase, Guid? cursor, bool completed) =>
            await control.WriteAsync(
                new ScoringControlState(fingerprint, phase, cursor, completed, time.GetUtcNow(), failures.Count == 0 ? null : new Dictionary<Guid, int>(failures), phase1Open, phase1Cursor),
                cancellationToken);

        for (var phase = firstPhase; phase <= 2 && outcome == "completed"; phase++)
        {
            lastPhase = phase;
            var cursor = phase == firstPhase ? firstCursor : null; // Where the next page starts.
            var recorded = cursor;                                 // Everything up to here is done (frozen at the first failure).
            var phaseFailed = false;
            var emptyPage = false;
            while (!emptyPage && outcome == "completed")
            {
                var page = await repository.GetRescoreListingsAsync(cursor, PageSize, cancellationToken);
                emptyPage = page.Count == 0;
                foreach (var item in page)
                {
                    if (time.GetElapsedTime(started) >= budget)
                    {
                        outcome = "truncated";
                        break;
                    }

                    var result = await HandleAsync(phase, item, embeddingId, failures, cancellationToken);
                    switch (result)
                    {
                        case Result.Ok:
                            progress.Ok++;
                            metrics.ListingRescored("ok");
                            break;
                        case Result.Skipped:
                            progress.Skipped++;
                            metrics.ListingRescored("skipped");
                            break;
                        case Result.Failed:
                            progress.Failed++;
                            phaseFailed = true;
                            metrics.ListingRescored("failed");
                            break;
                    }

                    cursor = item.ListingId;
                    recorded = phaseFailed ? recorded : item.ListingId;
                }

                if (!emptyPage)
                {
                    await SaveAsync(phase, recorded, false);
                }
            }

            if (outcome != "completed")
            {
                break;
            }

            if (phase == 1)
            {
                // A failure in phase 1 does not hold phase 2 back for the other listings; phase 1 is taken up again at the next run.
                phase1Open = phaseFailed;
                phase1Cursor = phaseFailed ? recorded : null;
                await SaveAsync(2, null, false);
                continue;
            }

            if (phaseFailed || phase1Open)
            {
                outcome = "failed";
                await SaveAsync(2, recorded, false);
                break;
            }

            await SaveAsync(2, null, true);
        }

        AiLog.RescoreFinished(logger, outcome, progress.Ok, progress.Failed, progress.Skipped, lastPhase);
    }

    private sealed class Progress
    {
        public int Ok { get; set; }

        public int Failed { get; set; }

        public int Skipped { get; set; }
    }

    private enum Result
    {
        NotApplicable,
        Ok,
        Skipped,
        Failed,
    }

    private string CurrentFingerprint() => ScoringFingerprint.Compute(matching.Value, EmbeddingText.EmbeddingId(embeddings.ModelId));

    private async Task<Result> HandleAsync(int phase, RescoreListing item, string embeddingId, Dictionary<Guid, int> failures, CancellationToken cancellationToken)
    {
        if (failures.TryGetValue(item.ListingId, out var earlier) && earlier >= MaxFailuresPerListing)
        {
            AiLog.RescoreSkipped(logger, item.ListingId, "failed too often for this scoring fingerprint");
            return Result.Skipped;
        }

        try
        {
            using var scope = RecomputeScope.Begin();
            return phase == 1
                ? await ReEmbedAsync(item, embeddingId, cancellationToken)
                : await RematchAsync(item, embeddingId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var count = failures.GetValueOrDefault(item.ListingId) + 1;
            failures[item.ListingId] = count;
            if (count >= MaxFailuresPerListing)
            {
                AiLog.RescoreGaveUp(logger, item.ListingId, count, exception.GetType().Name);
                return Result.Skipped;
            }

            AiLog.RescoreFailed(logger, item.ListingId, exception.GetType().Name);
            return Result.Failed;
        }
    }

    /// <summary>Phase 1: a listing whose embedding was made with another text or model goes through the chain again (cached steps, one embedding call).</summary>
    private async Task<Result> ReEmbedAsync(RescoreListing item, string embeddingId, CancellationToken cancellationToken)
    {
        if (item.EmbeddingId is null || item.EmbeddingId == embeddingId)
        {
            return Result.NotApplicable;
        }

        await runner.RunAsync(item.ListingId, cancellationToken);

        // The run may have done nothing (a chip-match hold, the lease held by another invocation, the embedding step blocked): count the listing as done only when
        // it now has the current embedding id.
        repository.ResetTracking();
        var listing = await repository.GetListingAsync(item.ListingId, cancellationToken);
        if (listing?.Embedding?.ModelId == embeddingId)
        {
            return Result.Ok;
        }

        AiLog.RescoreSkipped(logger, item.ListingId, "the embedding was not refreshed (held, busy or switched off)");
        return Result.Skipped;
    }

    /// <summary>Phase 2: the matching and the documents of a listing with a current embedding, under its lease.</summary>
    private async Task<Result> RematchAsync(RescoreListing item, string embeddingId, CancellationToken cancellationToken)
    {
        if (item.EmbeddingId != embeddingId)
        {
            return Result.NotApplicable;
        }

        var owner = Guid.NewGuid();
        if (!await repository.TryAcquireLeaseAsync(item.ListingId, owner, time.GetUtcNow(), ai.Value.LeaseDuration, cancellationToken))
        {
            // Another invocation is working on the listing; its matching uses the same settings, so nothing is lost.
            AiLog.RescoreSkipped(logger, item.ListingId, "the listing lease is held");
            return Result.Skipped;
        }

        try
        {
            repository.ResetTracking();
            var listing = await repository.GetListingAsync(item.ListingId, cancellationToken);
            if (listing is null || listing.Status != Domain.AiListingStatus.Active || listing.Embedding?.ModelId != embeddingId)
            {
                return Result.NotApplicable;
            }

            var run = await matcher.RunAsync(listing, cancellationToken);
            await projector.WriteAsync(listing, cancellationToken);
            await projector.WriteCounterpartsAsync(run.AffectedCounterparts, cancellationToken);
            await erasureGuard.EnsureNotErasedAsync(item.ListingId, run.AffectedCounterparts, cancellationToken);
            return Result.Ok;
        }
        finally
        {
            // Not cancellable on purpose; no progress is recorded (the version counters belong to the chain).
            await repository.AbandonLeaseAsync(item.ListingId, owner, CancellationToken.None);
        }
    }
}
