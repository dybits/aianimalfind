using System.Diagnostics;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Guards;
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
/// </summary>
public sealed class AnalysisChainRunner(
    IAiRepository repository,
    IUnitOfWork unitOfWork,
    ITraitExtractor extractor,
    ITextEmbeddingProvider embeddings,
    IPhotoReader photos,
    UsageGuard guard,
    AiAvailability availability,
    ResultProjector projector,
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

                if (await repository.TryReleaseLeaseAsync(listingId, owner, requested, cancellationToken))
                {
                    return;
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

                if (!cycleChecked)
                {
                    var availabilityDecision = guard.CheckAvailability();
                    if (availabilityDecision.Outcome == GuardOutcome.Unavailable)
                    {
                        blocked = true;
                        disabled = availabilityDecision.Reason == "disabled";
                        cut = true;
                        break;
                    }

                    var cycleDecision = guard.CheckCycle(listing);
                    if (cycleDecision.Outcome == GuardOutcome.Deferred)
                    {
                        await DeferAsync(listing, photo, cycleDecision, cancellationToken);
                        cut = true;
                        break;
                    }

                    cycleChecked = true;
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

        if (calls > 0)
        {
            var day = DailySchedule.DayOf(time.GetUtcNow());
            var usage = await repository.GetDailyUsageAsync(day, cancellationToken);
            AiLog.DailyUsageLogged(logger, day, usage.ClaudeCalls, usage.CostMicroUsd);
        }

        var embedded = await UpdateAnalysisAsync(listing, included, merged, cancellationToken);
        listing.SetAnalysisState(StateOf(listing, included.Count, disabled), notice);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await projector.WriteAsync(listing, cancellationToken);

        return new CycleSummary(calls, reused, embedded);
    }

    private async Task DeferAsync(AiListing listing, AiPhoto photo, GuardDecision decision, CancellationToken cancellationToken)
    {
        var until = decision.Until ?? DailySchedule.NextRun(time.GetUtcNow());
        photo.Defer(until);
        metrics.PhotoDeferred(decision.Reason);
        AiLog.PhotoDeferred(logger, listing.ListingId, photo.PhotoId, until, decision.Reason);
        await marker.SetNextDueAsync(until, cancellationToken);
    }

    private async Task<bool> UpdateAnalysisAsync(AiListing listing, List<Guid> included, MergedTraits merged, CancellationToken cancellationToken)
    {
        if (included.Count == 0)
        {
            // No usable photo is left: the traits, the embedding and (later) the pairs go, so the listing disappears from the others' lists.
            listing.ClearAnalysis();
            return false;
        }

        var now = time.GetUtcNow();
        var text = EmbeddingText.Build(merged);
        var hash = EmbeddingText.Hash(text);
        listing.SetTraits(merged, hash, now);

        var current = listing.Embedding;
        if (current is not null && current.ModelId == embeddings.ModelId && current.TraitsHash.AsSpan().SequenceEqual(hash))
        {
            return false;
        }

        var vector = await embeddings.EmbedAsync(text, cancellationToken);
        await repository.AddEmbeddingCallAsync(DailySchedule.DayOf(now), cancellationToken);
        metrics.EmbeddingCall();
        listing.SetEmbedding(embeddings.ModelId, vector, hash, now);
        AiLog.EmbeddingMade(logger, listing.ListingId, embeddings.ModelId);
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

    private readonly record struct CycleSummary(int Calls, int Reused, bool Embedded);
}
