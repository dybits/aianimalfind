using AiAnalysis.Application.Abstractions;
using AiAnalysis.Domain;
using Microsoft.Extensions.Logging;

namespace AiAnalysis.Application.Observability;

/// <summary>
/// The structured log events of the AI service, 9001 to 9199. Logs carry ids, codes and counts only: never photo bytes, traits,
/// descriptions, prompts, model output, the API key, connection strings or the author reference.
/// </summary>
public static partial class AiLog
{
    [LoggerMessage(EventId = 9001, Level = LogLevel.Warning, Message = "AI disabled: key missing. Photos stay pending until the Anthropic API key is set in Key Vault and the function restarts.")]
    public static partial void KeyMissing(ILogger logger);

    [LoggerMessage(EventId = 9002, Level = LogLevel.Information, Message = "AI disabled: the kill switch (Ai:Enabled) is off. Photos stay pending.")]
    public static partial void KillSwitchOff(ILogger logger);

    [LoggerMessage(EventId = 9003, Level = LogLevel.Error, Message = "The Anthropic API key was rejected (HTTP {StatusCode}). The AI stays unavailable until the function restarts with a valid key.")]
    public static partial void KeyRejected(ILogger logger, int statusCode);

    [LoggerMessage(EventId = 9101, Level = LogLevel.Warning, Message = "Ignored listing state document: {Reason}.")]
    public static partial void StateIgnored(ILogger logger, string reason);

    [LoggerMessage(EventId = 9102, Level = LogLevel.Information, Message = "Listing {ListingId}: state document version {Version} is not newer than {StoredVersion}; nothing to do.")]
    public static partial void StateNotNewer(ILogger logger, Guid listingId, long version, long storedVersion);

    [LoggerMessage(EventId = 9103, Level = LogLevel.Information, Message = "Listing {ListingId}: purged ({Reason}).")]
    public static partial void ListingPurged(ILogger logger, Guid listingId, string reason);

    [LoggerMessage(EventId = 9104, Level = LogLevel.Information, Message = "Listing {ListingId}: {Status}; analysis data is kept until {PurgeAfter:O}.")]
    public static partial void ListingHidden(ILogger logger, Guid listingId, AiListingStatus status, DateTimeOffset purgeAfter);

    [LoggerMessage(EventId = 9110, Level = LogLevel.Information, Message = "Listing {ListingId}: chain finished with {Calls} model calls, {Reused} reused steps, embedding made: {Embedded}, in {DurationMs} ms.")]
    public static partial void ChainFinished(ILogger logger, Guid listingId, int calls, int reused, bool embedded, long durationMs);

    [LoggerMessage(EventId = 9111, Level = LogLevel.Information, Message = "Listing {ListingId}, photo {PhotoId}: {Mode} step {Outcome}; {InputTokens} in, {OutputTokens} out, {CacheReadTokens} cached tokens; estimated cost {CostMicroUsd} micro-USD.")]
    public static partial void StepDone(ILogger logger, Guid listingId, Guid photoId, StepMode mode, StepOutcome outcome, int inputTokens, int outputTokens, int cacheReadTokens, long costMicroUsd);

    [LoggerMessage(EventId = 9112, Level = LogLevel.Warning, Message = "Listing {ListingId}, photo {PhotoId}: the model call ended with {Status}.")]
    public static partial void StepFailed(ILogger logger, Guid listingId, Guid photoId, ExtractionStatus status);

    [LoggerMessage(EventId = 9113, Level = LogLevel.Information, Message = "Listing {ListingId}, photo {PhotoId}: deferred until {Until:O} ({Reason}).")]
    public static partial void PhotoDeferred(ILogger logger, Guid listingId, Guid photoId, DateTimeOffset until, string reason);

    [LoggerMessage(EventId = 9114, Level = LogLevel.Information, Message = "Listing {ListingId}: embedding made with {ModelId}.")]
    public static partial void EmbeddingMade(ILogger logger, Guid listingId, string modelId);

    [LoggerMessage(EventId = 9115, Level = LogLevel.Information, Message = "Listing {ListingId}: another invocation holds the lease; it will process version {Version}.")]
    public static partial void LeaseHeld(ILogger logger, Guid listingId, long version);

    [LoggerMessage(EventId = 9116, Level = LogLevel.Warning, Message = "Listing {ListingId}, photo {PhotoId}: the photo blob does not exist; skipped.")]
    public static partial void PhotoMissing(ILogger logger, Guid listingId, Guid photoId);

    [LoggerMessage(EventId = 9150, Level = LogLevel.Information, Message = "Listing {ListingId}: context step {Outcome}; {InputTokens} in, {OutputTokens} out tokens; estimated cost {CostMicroUsd} micro-USD.")]
    public static partial void ContextDone(ILogger logger, Guid listingId, ContextOutcome outcome, int inputTokens, int outputTokens, long costMicroUsd);

    [LoggerMessage(EventId = 9151, Level = LogLevel.Information, Message = "Listing {ListingId}: context step reused, no model call.")]
    public static partial void ContextReused(ILogger logger, Guid listingId);

    [LoggerMessage(EventId = 9152, Level = LogLevel.Information, Message = "Listing {ListingId}: context step deferred until {Until:O} ({Reason}).")]
    public static partial void ContextDeferred(ILogger logger, Guid listingId, DateTimeOffset until, string reason);

    [LoggerMessage(EventId = 9153, Level = LogLevel.Warning, Message = "Listing {ListingId}: the context step ended with {Status}.")]
    public static partial void ContextFailed(ILogger logger, Guid listingId, ExtractionStatus status);

    [LoggerMessage(EventId = 9120, Level = LogLevel.Information, Message = "Daily run: nothing is due ({Reason}); the database was not opened.")]
    public static partial void MaintenanceIdle(ILogger logger, string reason);

    [LoggerMessage(EventId = 9121, Level = LogLevel.Information, Message = "Daily run: {Purged} purged, {Resumed} resumed, {Replayed} dead-lettered documents replayed, {Erased} erasure tombstones handled.")]
    public static partial void MaintenanceDone(ILogger logger, int purged, int resumed, int replayed, int erased);

    [LoggerMessage(EventId = 9122, Level = LogLevel.Warning, Message = "Daily run: listing {ListingId} could not be processed ({ExceptionType}).")]
    public static partial void MaintenanceItemFailed(ILogger logger, Guid listingId, string exceptionType);

    [LoggerMessage(EventId = 9130, Level = LogLevel.Warning, Message = "Model call failed with {Reason}; retry {Attempt} in {DelayMs} ms.")]
    public static partial void ProviderRetry(ILogger logger, string reason, int attempt, long delayMs);

    [LoggerMessage(EventId = 9132, Level = LogLevel.Warning, Message = "The model API rejected the request with HTTP {StatusCode} (error type {ErrorType}, request id {RequestId}): {ErrorMessage}")]
    public static partial void ProviderRejected(ILogger logger, int statusCode, string errorType, string requestId, string errorMessage);

    [LoggerMessage(EventId = 9131, Level = LogLevel.Warning, Message = "The model declined to analyse a photo (category {Category}).")]
    public static partial void ModelDeclined(ILogger logger, string category);

    [LoggerMessage(EventId = 9140, Level = LogLevel.Information, Message = "Usage today ({Day}): {ClaudeCalls} model calls, estimated {CostMicroUsd} micro-USD.")]
    public static partial void DailyUsageLogged(ILogger logger, DateOnly day, int claudeCalls, long costMicroUsd);

    [LoggerMessage(EventId = 9210, Level = LogLevel.Information, Message = "Listing {ListingId} erased: {Pairs} pairs, {Counterparts} counterparts rewritten, {AuthorCalls} author calls removed.")]
    public static partial void ListingErased(ILogger logger, Guid listingId, int pairs, int counterparts, int authorCalls);

    [LoggerMessage(EventId = 9211, Level = LogLevel.Error, Message = "Erasure of listing {ListingId} failed ({ExceptionType}); the tombstone stays and the erasure is retried.")]
    public static partial void ErasureFailed(ILogger logger, Guid listingId, string exceptionType);

    [LoggerMessage(EventId = 9212, Level = LogLevel.Error, Message = "Listing {ListingId} was erased, but its tombstone could not be removed: the identity may not delete in listing-state (INFRA-018). The data is gone; the tombstone holds no personal data.")]
    public static partial void ErasureTombstoneNotRemoved(ILogger logger, Guid listingId);

    [LoggerMessage(EventId = 9213, Level = LogLevel.Warning, Message = "{Count} erasure tombstones are still present at the start of the daily run: an erasure was not finished.")]
    public static partial void ErasureTombstonesPending(ILogger logger, int count);

    [LoggerMessage(EventId = 9214, Level = LogLevel.Error, Message = "Listing {ListingId} was erased while a run was writing its data (state blob: {State}); everything is purged again.")]
    public static partial void LateResultPurged(ILogger logger, Guid listingId, StateExistence state);

    [LoggerMessage(EventId = 9215, Level = LogLevel.Error, Message = "Daily run: the erasure tombstone list is incomplete; some erasures may not have been looked at.")]
    public static partial void ErasureTombstonesTruncated(ILogger logger);

    [LoggerMessage(EventId = 9201, Level = LogLevel.Debug, Message = "Listing {ListingId}: analysis is on hold (live chip match); no call was made.")]
    public static partial void AnalysisHeld(ILogger logger, Guid listingId);

    [LoggerMessage(EventId = 9202, Level = LogLevel.Information, Message = "Listing {ListingId}: matching found {Candidates} candidates, stored {Stored}, deleted {Deleted} pairs ({Penalised} lowered by a trait conflict) in {DurationMs} ms.")]
    public static partial void MatchingDone(ILogger logger, Guid listingId, int candidates, int stored, int deleted, int penalised, long durationMs);

    [LoggerMessage(EventId = 9204, Level = LogLevel.Information, Message = "Rescoring sweep started for scoring fingerprint {Fingerprint}: phase {Phase}, cursor {Cursor}.")]
    public static partial void RescoreStarted(ILogger logger, string fingerprint, int phase, Guid? cursor);

    [LoggerMessage(EventId = 9205, Level = LogLevel.Information, Message = "Rescoring sweep {Result}: {Ok} listings done, {Failed} failed, {Skipped} skipped; phase {Phase}.")]
    public static partial void RescoreFinished(ILogger logger, string result, int ok, int failed, int skipped, int phase);

    [LoggerMessage(EventId = 9206, Level = LogLevel.Information, Message = "Rescoring sweep: listing {ListingId} skipped ({Reason}).")]
    public static partial void RescoreSkipped(ILogger logger, Guid listingId, string reason);

    [LoggerMessage(EventId = 9207, Level = LogLevel.Warning, Message = "Rescoring sweep: listing {ListingId} failed ({ExceptionType}); the sweep stays open and tries again tomorrow.")]
    public static partial void RescoreFailed(ILogger logger, Guid listingId, string exceptionType);

    [LoggerMessage(EventId = 9208, Level = LogLevel.Warning, Message = "Rescoring sweep: listing {ListingId} failed {Failures} times ({ExceptionType}); it is skipped for this scoring fingerprint so the sweep can finish.")]
    public static partial void RescoreGaveUp(ILogger logger, Guid listingId, int failures, string exceptionType);

    [LoggerMessage(EventId = 9203, Level = LogLevel.Warning, Message = "{Affected} counterpart documents are affected; only {Cap} are rewritten now, the rest heal at their next cycle.")]
    public static partial void CounterpartRewriteCapped(ILogger logger, int affected, int cap);
}
