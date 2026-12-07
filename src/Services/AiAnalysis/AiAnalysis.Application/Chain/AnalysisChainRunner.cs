using System.Diagnostics;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Guards;
using AiAnalysis.Application.Matching;
using AiAnalysis.Application.Observability;
using AiAnalysis.Application.Projection;
using AiAnalysis.Application.Reconcile;
using AiAnalysis.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AiAnalysis.Application.Chain;

/// <summary>
/// Runs the analysis chain of one listing (BR-1, BR-10 to BR-13, US-1, US-4, US-7). One chain at a time per listing (a lease row); the photos
/// go to the model one by one in gallery order - the first usable photo as a full analysis, later ones as additions to the traits so far -
/// and every step is cached by its chain key, so a rebuild after a photo was removed reuses all steps whose preceding chain is unchanged. The
/// merged traits are embedded once at the end, and again only when they changed. The result document is written last.
/// <para>
/// After the photos comes the context step (ADR-0026): one text-only call that turns the cleaned author text into facts, cached by a key that
/// does not depend on the photos. The photo steps never see the text. The facts join the traits in the one embedding text.
/// </para>
/// </summary>
public sealed class AnalysisChainRunner(
    IAiRepository repository,
    IUnitOfWork unitOfWork,
    ITraitExtractor extractor,
    IAuthorContextExtractor contextExtractor,
    ITextEmbeddingProvider embeddings,
    IPhotoReader photos,
    UsageGuard guard,
    AiAvailability availability,
    ResultProjector projector,
    ErasureGuard erasureGuard,
    MatchingRunner matcher,
    IMaintenanceMarker marker,
    IOptions<AiOptions> options,
    TimeProvider time,
    AiMetrics metrics,
    ILogger<AnalysisChainRunner> logger)
{
    /// <summary>Runs the chain until the processed version has caught up with the requested one. Throws when a dependency fails; the lease is given up first.</summary>
    public async Task RunAsync(Guid listingId, CancellationToken cancellationToken)
    {
        var owner = Guid.NewGuid();
        var settings = options.Value;

        if (!await repository.TryAcquireLeaseAsync(listingId, owner, time.GetUtcNow(), settings.LeaseDuration, cancellationToken))
        {
            var pending = await repository.GetRequestedVersionAsync(listingId, cancellationToken);
            AiLog.LeaseHeld(logger, listingId, pending);
            return;
        }

        // The counterparts whose documents this run wrote: the erasure guard rewrites them again if the account was erased meanwhile.
        var touched = new HashSet<Guid>();
        try
        {
            while (true)
            {
                var requested = await repository.GetRequestedVersionAsync(listingId, cancellationToken);
                var started = Stopwatch.GetTimestamp();
                var summary = await RunCycleAsync(listingId, owner, cancellationToken);
                var elapsed = Stopwatch.GetElapsedTime(started);
                metrics.ChainRun(elapsed.TotalMilliseconds);
                AiLog.ChainFinished(logger, listingId, summary.Calls, summary.Reused, summary.Embedded, (long)elapsed.TotalMilliseconds);
                touched.UnionWith(summary.Touched ?? []);

                if (await repository.TryReleaseLeaseAsync(listingId, owner, requested, cancellationToken))
                {
                    break;
                }

                // A newer version was requested while this cycle ran: the owner runs again before it lets go.
                await repository.RenewLeaseAsync(listingId, owner, time.GetUtcNow(), settings.LeaseDuration, cancellationToken);
            }
        }
        catch
        {
            // Not cancellable on purpose: the lease must be given up even when the invocation is being stopped.
            await repository.AbandonLeaseAsync(listingId, owner, CancellationToken.None);
            throw;
        }

        // ADR-0038: was the account erased while this run wrote? One properties request; a failure propagates (the trigger is retried).
        await erasureGuard.EnsureNotErasedAsync(listingId, touched, cancellationToken);
    }

    private async Task<CycleSummary> RunCycleAsync(Guid listingId, Guid owner, CancellationToken cancellationToken)
    {
        // Every cycle starts from the database: another invocation may have removed photos, closed the listing or moved the point meanwhile,
        // and a tracked copy from the previous cycle would hide that. Nothing is pending here (each cycle ends with a save).
        repository.ResetTracking();

        var listing = await repository.GetListingAsync(listingId, cancellationToken);
        if (listing is null || listing.Status != AiListingStatus.Active)
        {
            return default;
        }

        var settings = options.Value;
        var now = time.GetUtcNow();
        listing.EnsureWork();

        if (listing.AnalysisHeld)
        {
            // A live chip match (FEAT-017, ADR-0027): no photo step, no context step, no embedding and no change of the traits. An existing
            // embedding is kept (it still takes part in matching); new photos stay pending until the hold is lifted. The guard sits before the
            // photo loop, so the analysis and the context row are never cleared for a held listing.
            listing.SetAnalysisState(listing.Embedding is null ? AnalysisState.Held : AnalysisState.Analysed, listing.Notice);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            var heldTouched = await FinishAsync(listing, cancellationToken);
            metrics.AnalysisHeld();
            AiLog.AnalysisHeld(logger, listingId);
            return new CycleSummary(0, 0, false, heldTouched);
        }

        foreach (var photo in listing.Photos.Where(photo => photo.IsDue(now)))
        {
            photo.ResetToPending();
        }

        var steps = new List<PhotoStep>(await repository.GetStepsAsync(listingId, cancellationToken));
        var ordered = listing.OrderedPhotos.ToList();

        var included = new List<Guid>();
        var handled = new HashSet<Guid>();
        var merged = MergedTraits.Empty;
        var notice = ListingNotice.None;
        var calls = 0;
        var reused = 0;
        var cycleChecked = false;
        var cut = false;
        var blocked = false;
        var disabled = false;

        // The availability and cycle checks run at most once per cycle, whichever step (a photo or the context step) needs a call first.
        GuardDecision CheckAvailabilityAndCycleOnce()
        {
            if (cycleChecked)
            {
                return GuardDecision.Allow;
            }

            var availabilityDecision = guard.CheckAvailability();
            if (availabilityDecision.Outcome == GuardOutcome.Unavailable)
            {
                return availabilityDecision;
            }

            var cycleDecision = guard.CheckCycle(listing);
            if (cycleDecision.Outcome == GuardOutcome.Deferred)
            {
                return cycleDecision;
            }

            cycleChecked = true;
            return GuardDecision.Allow;
        }

        foreach (var photo in ordered)
        {
            var key = ChainKey.Compute(included, extractor.PromptVersion, extractor.ModelId);
            var step = steps.Find(candidate => candidate.PhotoId == photo.PhotoId
                && candidate.ChainKey.AsSpan().SequenceEqual(key)
                && candidate.PromptVersion == extractor.PromptVersion
                && candidate.ModelId == extractor.ModelId);
            var output = step is null ? null : StepOutputJson.TryDeserialize(step.ResultJson);

            if (output is null && photo.State is PhotoState.Failed or PhotoState.Deferred)
            {
                // The photo waits for a later attempt (a cap or a failed day); the photos behind it depend on it, so the chain stops here.
                cut = true;
                break;
            }

            if (output is null)
            {
                var mode = included.Count == 0 ? StepMode.Full : StepMode.Incremental;

                var cycleOrAvailability = CheckAvailabilityAndCycleOnce();
                if (cycleOrAvailability.Outcome == GuardOutcome.Unavailable)
                {
                    blocked = true;
                    disabled = cycleOrAvailability.Reason == "disabled";
                    cut = true;
                    break;
                }

                if (cycleOrAvailability.Outcome == GuardOutcome.Deferred)
                {
                    await DeferAsync(listing, photo, cycleOrAvailability, cancellationToken);
                    cut = true;
                    break;
                }

                if (calls >= settings.MaxCallsPerCycle)
                {
                    await DeferAsync(listing, photo, new GuardDecision(GuardOutcome.Deferred, DailySchedule.NextRun(now), "calls-per-cycle"), cancellationToken);
                    cut = true;
                    break;
                }

                // Read first, reserve second: a missing blob must not use up a slot of the caps.
                var image = await photos.ReadAsync(StateDocumentRules.PhotoBlobName(listingId, photo.PhotoId), settings.MaxImageBytes, cancellationToken);
                if (image is null)
                {
                    AiLog.PhotoMissing(logger, listingId, photo.PhotoId);
                    photo.Fail(time.GetUtcNow(), DailySchedule.NextRun(time.GetUtcNow()), permanent: false);
                    await marker.SetNextDueAsync(photo.DeferredUntil ?? DailySchedule.NextRun(time.GetUtcNow()), cancellationToken);
                    cut = true;
                    break;
                }

                var callDecision = await guard.CheckCallAsync(listing, cancellationToken);
                if (callDecision.Outcome == GuardOutcome.Deferred)
                {
                    await DeferAsync(listing, photo, callDecision, cancellationToken);
                    cut = true;
                    break;
                }

                var started = Stopwatch.GetTimestamp();
                var result = await extractor.ExtractAsync(new ExtractionRequest(mode, image, mode == StepMode.Incremental ? merged : null), cancellationToken);
                var duration = Stopwatch.GetElapsedTime(started);

                if (result.Calls > 1)
                {
                    // The reservation covered one request; the transport retries and the cut-off retry were billed too and count against the caps.
                    await repository.AddExtraCallsAsync(DailySchedule.DayOf(time.GetUtcNow()), listing.AuthorRef, time.GetUtcNow(), result.Calls - 1, cancellationToken);
                }

                if (result.Status is ExtractionStatus.Succeeded or ExtractionStatus.Declined)
                {
                    output = result.Output!;
                    var json = StepOutputJson.Serialize(output);
                    if (step is not null)
                    {
                        // The stored result could not be read: replace the row (the unique key allows one step per photo, chain, prompt and model).
                        await repository.DeleteStepAsync(step, cancellationToken);
                        steps.Remove(step);
                    }

                    var newStep = new PhotoStep(photo.PhotoId, key, extractor.PromptVersion, extractor.ModelId, mode, output, json, result.Usage, time.GetUtcNow());
                    repository.AddStep(newStep);
                    steps.Add(newStep);
                    calls++;

                    await repository.AddClaudeUsageAsync(DailySchedule.DayOf(time.GetUtcNow()), result.Usage, cancellationToken);
                    metrics.ClaudeCall(mode.ToString(), duration.TotalMilliseconds, result.Usage.InputTokens, result.Usage.OutputTokens, result.Usage.CacheReadTokens, result.Usage.CacheWriteTokens, result.Usage.CostMicroUsd);
                    AiLog.StepDone(logger, listingId, photo.PhotoId, mode, output.Outcome, result.Usage.InputTokens, result.Usage.OutputTokens, result.Usage.CacheReadTokens, result.Usage.CostMicroUsd);
                    if (result.Status == ExtractionStatus.Declined)
                    {
                        metrics.PhotoFlagged("AiDeclined");
                    }
                }
                else
                {
                    AiLog.StepFailed(logger, listingId, photo.PhotoId, result.Status);
                    metrics.PhotoFailed(result.Status.ToString());
                    switch (result.Status)
                    {
                        case ExtractionStatus.KeyInvalid:
                            availability.MarkKeyInvalid(401);
                            blocked = true;
                            break;
                        case ExtractionStatus.TransientFailure:
                            photo.Fail(time.GetUtcNow(), DailySchedule.NextRun(time.GetUtcNow()), permanent: false);
                            await marker.SetNextDueAsync(photo.DeferredUntil ?? DailySchedule.NextRun(time.GetUtcNow()), cancellationToken);
                            break;
                        default:
                            photo.Fail(time.GetUtcNow(), DailySchedule.NextRun(time.GetUtcNow()), permanent: true);
                            break;
                    }

                    await unitOfWork.SaveChangesAsync(cancellationToken);
                    cut = true;
                    break;
                }

                await unitOfWork.SaveChangesAsync(cancellationToken);
                await repository.RenewLeaseAsync(listingId, owner, time.GetUtcNow(), settings.LeaseDuration, cancellationToken);
            }
            else
            {
                reused++;
            }

            handled.Add(photo.PhotoId);
            if (output.Outcome == StepOutcome.Animal && output.IsDifferentAnimal)
            {
                photo.MarkDifferentAnimal(time.GetUtcNow());
                notice = ListingNotice.DifferentAnimalPhoto;
                metrics.PhotoFlagged("DifferentAnimal");
            }
            else
            {
                if (output.IsIncluded)
                {
                    var before = merged.Conflicts;
                    merged = included.Count == 0 ? TraitMerger.Start(output.Traits) : TraitMerger.Apply(merged, output.Traits);
                    metrics.MergeConflicts(merged.Conflicts - before);
                    included.Add(photo.PhotoId);
                }

                photo.MarkAnalysed(time.GetUtcNow());
                metrics.PhotoAnalysed(output.Outcome.ToString());
            }
        }

        if (cut)
        {
            // The photos behind the cut depend on it: their earlier results stay cached, but they are no longer final.
            foreach (var photo in ordered.Where(photo => !handled.Contains(photo.PhotoId) && photo.State is PhotoState.Analysed or PhotoState.DifferentAnimal))
            {
                photo.ResetToPending();
            }

            if (blocked)
            {
                await marker.SetNextDueAsync(DailySchedule.NextRun(time.GetUtcNow()), cancellationToken);
            }
        }

        var facts = await RunContextStepAsync();

        if (calls > 0)
        {
            var day = DailySchedule.DayOf(time.GetUtcNow());
            var usage = await repository.GetDailyUsageAsync(day, cancellationToken);
            AiLog.DailyUsageLogged(logger, day, usage.ClaudeCalls, usage.CostMicroUsd);
        }

        var embedded = await UpdateAnalysisAsync(listing, included, merged, facts, cancellationToken);
        listing.SetAnalysisState(StateOf(listing, included.Count, disabled), notice);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        var touched = await FinishAsync(listing, cancellationToken);

        return new CycleSummary(calls, reused, embedded, touched);

        // The context step (ADR-0026, 02-architecture 5.1). Returns the facts the embedding text may use; null means "traits only".
        async Task<string?> RunContextStepAsync()
        {
            if (included.Count == 0)
            {
                // No usable photo: the text is never sent to the model and never embedded on its own (ClearAnalysis drops the context row).
                return null;
            }

            var text = listing.AuthorText;
            if (text is null)
            {
                listing.ClearContextRow();
                return null;
            }

            var key = ContextKey.Compute(contextExtractor.PromptVersion, contextExtractor.ModelId, listing.Species, text);
            var row = listing.Context;
            if (row is not null && row.Matches(key, contextExtractor.PromptVersion, contextExtractor.ModelId))
            {
                listing.ClearContextDue();
                metrics.ContextReused();
                AiLog.ContextReused(logger, listingId);
                return row.UsableFacts;
            }

            // A deferral or a transient failure keeps the previous facts, so a text-only edit that cannot be analysed yet leaves the embedding alone.
            var previousFacts = row?.UsableFacts;

            var decision = blocked ? new GuardDecision(GuardOutcome.Unavailable, null, "unavailable") : CheckAvailabilityAndCycleOnce();
            if (decision.Outcome == GuardOutcome.Allowed)
            {
                decision = await guard.CheckCallAsync(listing, cancellationToken);
            }

            if (decision.Outcome != GuardOutcome.Allowed)
            {
                blocked |= decision.Outcome == GuardOutcome.Unavailable;
                await DeferContextAsync(listing, decision.Until ?? DailySchedule.NextRun(time.GetUtcNow()), decision.Reason, cancellationToken);
                return previousFacts;
            }

            var started = Stopwatch.GetTimestamp();
            var result = await contextExtractor.ExtractAsync(new ContextExtractionRequest(listing.Species, text), cancellationToken);
            var duration = Stopwatch.GetElapsedTime(started);
            var callTime = time.GetUtcNow();

            if (result.Calls > 1)
            {
                await repository.AddExtraCallsAsync(DailySchedule.DayOf(callTime), listing.AuthorRef, callTime, result.Calls - 1, cancellationToken);
            }

            string? usableFacts = null;
            switch (result.Status)
            {
                case ExtractionStatus.Succeeded or ExtractionStatus.Declined:
                    var outcome = result.Status == ExtractionStatus.Declined ? ContextOutcome.Declined : result.Outcome ?? ContextOutcome.NoFacts;
                    usableFacts = outcome == ContextOutcome.Facts ? result.Facts : null;
                    listing.SetContext(key, contextExtractor.PromptVersion, contextExtractor.ModelId, outcome, usableFacts, result.Usage, callTime);
                    calls++;
                    await repository.AddClaudeUsageAsync(DailySchedule.DayOf(callTime), result.Usage, cancellationToken);
                    metrics.ClaudeCall("Context", duration.TotalMilliseconds, result.Usage.InputTokens, result.Usage.OutputTokens, result.Usage.CacheReadTokens, result.Usage.CacheWriteTokens, result.Usage.CostMicroUsd);
                    metrics.ContextCall(outcome.ToString());
                    if (result.InstructionsDetected)
                    {
                        metrics.ContextInjectionSuspected();
                    }

                    metrics.ContextOutputScrubbed("email", result.OutputScrubbed.Email);
                    metrics.ContextOutputScrubbed("phone", result.OutputScrubbed.Phone);
                    metrics.ContextOutputScrubbed("link", result.OutputScrubbed.Link);
                    metrics.ContextOutputScrubbed("handle", result.OutputScrubbed.Handle);
                    AiLog.ContextDone(logger, listingId, outcome, result.Usage.InputTokens, result.Usage.OutputTokens, result.Usage.CostMicroUsd);
                    break;

                case ExtractionStatus.PermanentFailure:
                    calls++;
                    if (result.Usage != default)
                    {
                        // An invalid answer is billed too: it counts in the usage and the cost telemetry (SEC-016-06).
                        await repository.AddClaudeUsageAsync(DailySchedule.DayOf(callTime), result.Usage, cancellationToken);
                        metrics.ClaudeCall("Context", duration.TotalMilliseconds, result.Usage.InputTokens, result.Usage.OutputTokens, result.Usage.CacheReadTokens, result.Usage.CacheWriteTokens, result.Usage.CostMicroUsd);
                    }

                    if (result.InvalidAnswer && !listing.HasInvalidAnswerFor(key))
                    {
                        // The first invalid answer for this text is treated like a transient failure: previous facts stay, one more try at the next run.
                        listing.MarkContextInvalid(key);
                        metrics.ContextCall("InvalidAnswer");
                        AiLog.ContextFailed(logger, listingId, result.Status);
                        await DeferContextAsync(listing, DailySchedule.NextRun(callTime), "invalid-answer", cancellationToken);
                        return previousFacts;
                    }

                    // Final for this text (a provider rejection, or a second invalid answer in a row): the row says Failed, a changed text changes the key.
                    listing.SetContext(key, contextExtractor.PromptVersion, contextExtractor.ModelId, ContextOutcome.Failed, null, result.Usage, callTime);
                    metrics.ContextCall(ContextOutcome.Failed.ToString());
                    AiLog.ContextFailed(logger, listingId, result.Status);
                    break;

                case ExtractionStatus.KeyInvalid:
                    availability.MarkKeyInvalid(401);
                    blocked = true;
                    AiLog.ContextFailed(logger, listingId, result.Status);
                    await DeferContextAsync(listing, DailySchedule.NextRun(callTime), "key-invalid", cancellationToken);
                    return previousFacts;

                default:
                    // A transient failure: try again at the next daily run, with the previous facts meanwhile.
                    metrics.ContextCall("TransientFailure");
                    AiLog.ContextFailed(logger, listingId, result.Status);
                    await DeferContextAsync(listing, DailySchedule.NextRun(callTime), "transient-failure", cancellationToken);
                    return previousFacts;
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await repository.RenewLeaseAsync(listingId, owner, time.GetUtcNow(), settings.LeaseDuration, cancellationToken);
            return usableFacts;
        }
    }

    /// <summary>
    /// The end of a cycle (a held listing too): the vector matching (SQL only), then the listing's own result document, then the documents of the
    /// counterparts whose pairs changed. A failure propagates, the trigger is retried and every step is idempotent.
    /// </summary>
    private async Task<IReadOnlyList<Guid>> FinishAsync(AiListing listing, CancellationToken cancellationToken)
    {
        var run = await matcher.RunAsync(listing, cancellationToken);
        await projector.WriteAsync(listing, cancellationToken);
        await projector.WriteCounterpartsAsync(run.AffectedCounterparts, cancellationToken);
        return run.AffectedCounterparts;
    }

    private async Task DeferContextAsync(AiListing listing, DateTimeOffset until, string reason, CancellationToken cancellationToken)
    {
        listing.DeferContext(until);
        metrics.ContextDeferred(reason);
        AiLog.ContextDeferred(logger, listing.ListingId, until, reason);
        await marker.SetNextDueAsync(until, cancellationToken);
    }

    private async Task DeferAsync(AiListing listing, AiPhoto photo, GuardDecision decision, CancellationToken cancellationToken)
    {
        var until = decision.Until ?? DailySchedule.NextRun(time.GetUtcNow());
        photo.Defer(until);
        metrics.PhotoDeferred(decision.Reason);
        AiLog.PhotoDeferred(logger, listing.ListingId, photo.PhotoId, until, decision.Reason);
        await marker.SetNextDueAsync(until, cancellationToken);
    }

    private async Task<bool> UpdateAnalysisAsync(AiListing listing, List<Guid> included, MergedTraits merged, string? authorFacts, CancellationToken cancellationToken)
    {
        if (included.Count == 0)
        {
            // No usable photo is left: the traits, the embedding and (later) the pairs go, so the listing disappears from the others' lists.
            listing.ClearAnalysis();
            return false;
        }

        var now = time.GetUtcNow();
        var text = EmbeddingText.Build(merged, authorFacts);
        var hash = EmbeddingText.Hash(text);
        listing.SetTraits(merged, hash, now);

        var embeddingId = EmbeddingText.EmbeddingId(embeddings.ModelId);
        var current = listing.Embedding;
        if (current is not null && current.ModelId == embeddingId && current.TraitsHash.AsSpan().SequenceEqual(hash))
        {
            return false;
        }

        var vector = await embeddings.EmbedAsync(text, cancellationToken);
        await repository.AddEmbeddingCallAsync(DailySchedule.DayOf(now), cancellationToken);
        metrics.EmbeddingCall();
        listing.SetEmbedding(embeddingId, vector, hash, now);
        AiLog.EmbeddingMade(logger, listing.ListingId, embeddingId);
        return true;
    }

    private static AnalysisState StateOf(AiListing listing, int includedCount, bool disabled)
    {
        if (includedCount > 0)
        {
            return AnalysisState.Analysed;
        }

        var photos = listing.Photos;
        if (photos.Count == 0 || photos.Any(photo => photo.State is PhotoState.Pending or PhotoState.Deferred))
        {
            return disabled ? AnalysisState.Disabled : AnalysisState.Pending;
        }

        return photos.Any(photo => photo.State == PhotoState.Failed) ? AnalysisState.Failed : AnalysisState.Unusable;
    }

    private readonly record struct CycleSummary(int Calls, int Reused, bool Embedded, IReadOnlyList<Guid>? Touched = null);
}
