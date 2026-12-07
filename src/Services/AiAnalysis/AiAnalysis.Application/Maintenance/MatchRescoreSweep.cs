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

        var budget = matching.Value.RescoreBudget;
        var started = time.GetTimestamp();
        int ok = 0, failed = 0, skipped = 0;
        var outcome = "completed";

        for (var phase = state.Phase; phase <= 2 && outcome == "completed"; phase++)
        {
            var cursor = phase == state.Phase ? state.Cursor : null; // Where the next page starts.
            var recorded = cursor;                                   // Everything up to here is done (frozen at the first failure).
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

                    var result = await HandleAsync(phase, item, embeddingId, cancellationToken);
                    switch (result)
                    {
                        case Result.Ok:
                            ok++;
                            metrics.ListingRescored("ok");
                            break;
                        case Result.Skipped:
                            skipped++;
                            metrics.ListingRescored("skipped");
                            break;
                        case Result.Failed:
                            failed++;
                            phaseFailed = true;
                            metrics.ListingRescored("failed");
                            break;
                    }

                    cursor = item.ListingId;
                    recorded = phaseFailed ? recorded : item.ListingId;
                }

                if (!emptyPage)
                {
                    await control.WriteAsync(new ScoringControlState(fingerprint, phase, recorded, false, time.GetUtcNow()), cancellationToken);
                }
            }

            if (outcome != "completed")
            {
                break;
            }

            if (phaseFailed)
            {
                outcome = "failed";
                state = new ScoringControlState(fingerprint, phase, recorded, false, time.GetUtcNow());
                await control.WriteAsync(state, cancellationToken);
                break;
            }

            state = new ScoringControlState(fingerprint, phase + 1, null, false, time.GetUtcNow());
            if (phase == 2)
            {
                state = state with { Phase = 2, Completed = true };
            }

            await control.WriteAsync(state, cancellationToken);
        }

        AiLog.RescoreFinished(logger, outcome, ok, failed, skipped, state.Phase);
    }

    private enum Result
    {
        NotApplicable,
        Ok,
        Skipped,
        Failed,
    }

    private string CurrentFingerprint() => ScoringFingerprint.Compute(matching.Value, EmbeddingText.EmbeddingId(embeddings.ModelId));

    private async Task<Result> HandleAsync(int phase, RescoreListing item, string embeddingId, CancellationToken cancellationToken)
    {
        try
        {
            using var scope = RecomputeScope.Begin();
            return phase == 1
                ? await ReEmbedAsync(item, embeddingId, cancellationToken)
                : await RematchAsync(item, embeddingId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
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
        return Result.Ok;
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
