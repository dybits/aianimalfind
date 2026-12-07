using System.Diagnostics.Metrics;

namespace AiAnalysis.Application.Observability;

/// <summary>The meter <c>AIAnimalFind.AiAnalysis</c> (ADR-0017): counters and histograms for the analysis; tags are codes, never ids or text.</summary>
public sealed class AiMetrics : IDisposable
{
    public const string MeterName = "AIAnimalFind.AiAnalysis";

    private readonly Meter _meter;
    private readonly Counter<long> _analysed;
    private readonly Counter<long> _failed;
    private readonly Counter<long> _skipped;
    private readonly Counter<long> _capped;
    private readonly Counter<long> _deferred;
    private readonly Counter<long> _flagged;
    private readonly Counter<long> _claudeCalls;
    private readonly Counter<long> _tokens;
    private readonly Counter<long> _cost;
    private readonly Counter<long> _embeddingCalls;
    private readonly Counter<long> _mergeConflicts;
    private readonly Counter<long> _contextCalls;
    private readonly Counter<long> _contextReused;
    private readonly Counter<long> _contextDeferred;
    private readonly Counter<long> _contextInjection;
    private readonly Counter<long> _contextScrubbed;
    private readonly Counter<long> _held;
    private readonly Counter<long> _matchRuns;
    private readonly Counter<long> _pairsStored;
    private readonly Counter<long> _pairsDeleted;
    private readonly Counter<long> _documentsRewritten;
    private readonly Counter<long> _conflicts;
    private readonly Counter<long> _rescored;
    private readonly Counter<long> _erasurePurged;
    private readonly Counter<long> _erasureFailed;
    private readonly Counter<long> _erasureLate;
    private int _erasurePending;
    private readonly Histogram<double> _matchDuration;
    private readonly Histogram<double> _chainDuration;
    private readonly Histogram<double> _claudeDuration;

    public AiMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);

        _meter = meterFactory.Create(MeterName);
        _analysed = _meter.CreateCounter<long>("ai.photos.analysed", description: "Photos with a final step.");
        _failed = _meter.CreateCounter<long>("ai.photos.failed", description: "Photos the provider failed on.");
        _skipped = _meter.CreateCounter<long>("ai.photos.skipped", description: "Photos not analysed because the AI is off or the key is missing.");
        _capped = _meter.CreateCounter<long>("ai.photos.capped", description: "Photos stopped by a usage cap.");
        _deferred = _meter.CreateCounter<long>("ai.photos.deferred", description: "Photos deferred to a later run.");
        _flagged = _meter.CreateCounter<long>("ai.photos.flagged", description: "Photos flagged for moderators.");
        _claudeCalls = _meter.CreateCounter<long>("ai.claude.calls", description: "Model calls.");
        _tokens = _meter.CreateCounter<long>("ai.claude.tokens", description: "Model tokens by kind.");
        _cost = _meter.CreateCounter<long>("ai.cost.microusd", description: "Estimated model cost in millionths of a US dollar.");
        _embeddingCalls = _meter.CreateCounter<long>("ai.embedding.calls", description: "Embedding calls.");
        _mergeConflicts = _meter.CreateCounter<long>("ai.merge.conflicts", description: "Trait conflicts decided by the merge.");
        _contextCalls = _meter.CreateCounter<long>("ai.context.calls", description: "Context-step calls (author text), by outcome.");
        _contextReused = _meter.CreateCounter<long>("ai.context.reused", description: "Context steps answered from the stored result, no call.");
        _contextDeferred = _meter.CreateCounter<long>("ai.context.deferred", description: "Context steps deferred to a later run, by reason.");
        _contextInjection = _meter.CreateCounter<long>("ai.context.injection_suspected", description: "Context answers where the model reported instructions in the author text.");
        _contextScrubbed = _meter.CreateCounter<long>("ai.context.output_scrubbed", description: "Contacts the scrubber removed from the extracted facts, by category.");
        _held = _meter.CreateCounter<long>("ai.analysis.held", description: "Chain cycles that made no call because the listing has a live chip match.");
        _matchRuns = _meter.CreateCounter<long>("ai.match.runs", description: "Vector matching runs of a listing.");
        _pairsStored = _meter.CreateCounter<long>("ai.match.pairs_stored", description: "Pairs inserted or changed.");
        _pairsDeleted = _meter.CreateCounter<long>("ai.match.pairs_deleted", description: "Pairs deleted (no longer suggested, or the listing went away).");
        _erasurePurged = _meter.CreateCounter<long>("ai.erasure.purged", description: "Listings purged because their account was erased (scope account) or because Main deleted the listing for good (scope listing).");
        _erasureFailed = _meter.CreateCounter<long>("ai.erasure.failed", description: "Erasures that failed or could not remove the tombstone, by reason.");
        _erasureLate = _meter.CreateCounter<long>("ai.erasure.late_result_purged", description: "Runs that wrote data after the account was erased and purged it again.");
        _meter.CreateObservableGauge("ai.erasure.tombstones_pending", () => Volatile.Read(ref _erasurePending), description: "Erasure tombstones found at the start of the last daily run.");
        _documentsRewritten = _meter.CreateCounter<long>("ai.match.documents_rewritten", description: "Counterpart result documents rewritten because a pair changed.");
        _conflicts = _meter.CreateCounter<long>("ai.match.conflicts", description: "Scored pairs lowered by a trait conflict, by trait (colour or size).");
        _rescored = _meter.CreateCounter<long>("ai.rescore.listings", description: "Listings handled by the rescoring sweep, by result (ok, failed or skipped).");
        _matchDuration = _meter.CreateHistogram<double>("ai.match.duration", unit: "ms", description: "Duration of one matching run.");
        _chainDuration = _meter.CreateHistogram<double>("ai.chain.duration", unit: "ms", description: "Duration of one chain run.");
        _claudeDuration = _meter.CreateHistogram<double>("ai.claude.duration", unit: "ms", description: "Duration of one model call.");
    }

    public void PhotoAnalysed(string outcome) => _analysed.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void PhotoFailed(string status) => _failed.Add(1, new KeyValuePair<string, object?>("status", status));

    public void PhotoSkipped(string reason) => _skipped.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void PhotoCapped(string cap) => _capped.Add(1, new KeyValuePair<string, object?>("cap", cap));

    public void PhotoDeferred(string reason) => _deferred.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void PhotoFlagged(string reason) => _flagged.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void ClaudeCall(string mode, double durationMs, int input, int output, int cacheRead, int cacheWrite, long costMicroUsd)
    {
        _claudeCalls.Add(1, new KeyValuePair<string, object?>("mode", mode));
        _claudeDuration.Record(durationMs);
        _tokens.Add(input, new KeyValuePair<string, object?>("kind", "input"));
        _tokens.Add(output, new KeyValuePair<string, object?>("kind", "output"));
        _tokens.Add(cacheRead, new KeyValuePair<string, object?>("kind", "cache_read"));
        _tokens.Add(cacheWrite, new KeyValuePair<string, object?>("kind", "cache_write"));
        _cost.Add(costMicroUsd);
    }

    public void ContextCall(string outcome) => _contextCalls.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void ContextReused() => _contextReused.Add(1);

    public void ContextDeferred(string reason) => _contextDeferred.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void ContextInjectionSuspected() => _contextInjection.Add(1);

    public void ContextOutputScrubbed(string category, int count)
    {
        if (count > 0)
        {
            _contextScrubbed.Add(count, new KeyValuePair<string, object?>("category", category));
        }
    }

    public void EmbeddingCall() => _embeddingCalls.Add(1);

    public void MergeConflicts(int count)
    {
        if (count > 0)
        {
            _mergeConflicts.Add(count);
        }
    }

    public void AnalysisHeld() => _held.Add(1);

    public void MatchRun(double durationMs)
    {
        _matchRuns.Add(1);
        _matchDuration.Record(durationMs);
    }

    public void ListingRescored(string result) => _rescored.Add(1, new KeyValuePair<string, object?>("result", result));

    public void TraitConflict(string trait, int count)
    {
        if (count > 0)
        {
            _conflicts.Add(count, new KeyValuePair<string, object?>("trait", trait));
        }
    }

    public void PairsStored(int count)
    {
        if (count > 0)
        {
            _pairsStored.Add(count);
        }
    }

    public void PairsDeleted(int count)
    {
        if (count > 0)
        {
            _pairsDeleted.Add(count);
        }
    }

    public void DocumentsRewritten(int count)
    {
        if (count > 0)
        {
            _documentsRewritten.Add(count);
        }
    }

    /// <summary>A listing was erased; <paramref name="scope"/> is <c>account</c> (ADR-0038) or <c>listing</c> (the purge tombstone, ADR-0039).</summary>
    public void ErasurePurged(string scope) => _erasurePurged.Add(1, new KeyValuePair<string, object?>("scope", scope));

    public void ErasureFailed(string reason) => _erasureFailed.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void LateResultPurged() => _erasureLate.Add(1);

    /// <summary>Records how many erasure tombstones the daily run found at its start.</summary>
    public void TombstonesPending(int count) => Volatile.Write(ref _erasurePending, count);

    public void ChainRun(double durationMs) => _chainDuration.Record(durationMs);

    public void Dispose() => _meter.Dispose();
}
