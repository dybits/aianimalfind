using AiAnalysis.Domain;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.Application.Abstractions;

/// <summary>Asks the language model about one photo. The only place that talks to the provider; unit tests replace it.</summary>
public interface ITraitExtractor
{
    /// <summary>The version of the frozen system prompt and schemas; part of every chain key.</summary>
    string PromptVersion { get; }

    /// <summary>The model id; part of every chain key.</summary>
    string ModelId { get; }

    /// <summary>Analyses one photo. Never throws for provider problems: they come back as an <see cref="ExtractionStatus"/>.</summary>
    Task<ExtractionResult> ExtractAsync(ExtractionRequest request, CancellationToken cancellationToken);
}

/// <summary>What to ask: a full analysis, or the additions of a later photo to the known traits.</summary>
/// <param name="Mode">Full or incremental.</param>
/// <param name="Jpeg">The photo (JPEG bytes).</param>
/// <param name="Known">The merged traits so far; set for incremental requests only.</param>
public sealed record ExtractionRequest(StepMode Mode, ReadOnlyMemory<byte> Jpeg, MergedTraits? Known);

/// <summary>How a call ended.</summary>
public enum ExtractionStatus
{
    /// <summary>A valid, validated output.</summary>
    Succeeded,

    /// <summary>The model refused to look at the photo; it is stored as Unusable and flagged (US-6).</summary>
    Declined,

    /// <summary>Overload, rate limit, server error or timeout after the retries; one more attempt the next day.</summary>
    TransientFailure,

    /// <summary>The provider rejected the request or the answer was not valid (counted); no automatic retry.</summary>
    PermanentFailure,

    /// <summary>The key was rejected (401/403): the AI is unavailable until the next start.</summary>
    KeyInvalid,
}

/// <summary>The result of <see cref="ITraitExtractor.ExtractAsync"/>.</summary>
/// <param name="Status">How the call ended.</param>
/// <param name="Output">The validated output, for <see cref="ExtractionStatus.Succeeded"/> and <see cref="ExtractionStatus.Declined"/> (nothing contributed).</param>
/// <param name="Usage">Tokens and estimated cost of the successful attempt(s); zero when nothing was billed.</param>
/// <param name="Calls">How many requests were sent to the provider for this step (transport retries and the cut-off retry included); the caps count them all.</param>
public sealed record ExtractionResult(ExtractionStatus Status, StepOutput? Output, StepUsage Usage, int Calls = 1)
{
    public static ExtractionResult Succeeded(StepOutput output, StepUsage usage, int calls = 1) => new(ExtractionStatus.Succeeded, output, usage, calls);

    public static ExtractionResult Declined(StepUsage usage, int calls = 1) => new(ExtractionStatus.Declined, StepOutput.Nothing(StepOutcome.Unusable), usage, calls);

    public static ExtractionResult Failed(ExtractionStatus status, int calls = 1) => new(status, null, default, calls);
}

/// <summary>
/// Asks the language model for the facts about the animal in the cleaned author text (ADR-0026): a text-only call, no photo. The photo steps
/// never see the text; this is the only port that receives it.
/// </summary>
public interface IAuthorContextExtractor
{
    /// <summary>The version of the frozen context prompt and schema (<c>context-v1</c>); part of the context key.</summary>
    string PromptVersion { get; }

    /// <summary>The model id; part of the context key.</summary>
    string ModelId { get; }

    /// <summary>Extracts the facts. Never throws for provider problems: they come back as an <see cref="ExtractionStatus"/>.</summary>
    Task<ContextExtractionResult> ExtractAsync(ContextExtractionRequest request, CancellationToken cancellationToken);
}

/// <summary>What to ask the context step: the species the author chose and the cleaned text.</summary>
/// <param name="Species">The species of the listing.</param>
/// <param name="Text">The cleaned author text (never empty).</param>
public sealed record ContextExtractionRequest(SpeciesKind Species, AuthorText Text);

/// <summary>The result of <see cref="IAuthorContextExtractor.ExtractAsync"/>.</summary>
/// <param name="Status">How the call ended.</param>
/// <param name="Outcome">Facts or NoFacts for a succeeded call; <see langword="null"/> otherwise.</param>
/// <param name="Facts">The cleaned facts (one line, at most 400 characters), for the Facts outcome only.</param>
/// <param name="InstructionsDetected">The model said the text tried to give it instructions. Counted, never used for a decision.</param>
/// <param name="OutputScrubbed">What the output scrubber removed from the facts, per category (counts only).</param>
/// <param name="Usage">Tokens and estimated cost; zero when nothing was billed.</param>
/// <param name="Calls">How many requests were sent to the provider (retries included); the caps count them all.</param>
/// <param name="InvalidAnswer">The model answered but the answer was not valid; billed, and retried once by the runner.</param>
public sealed record ContextExtractionResult(
    ExtractionStatus Status,
    ContextOutcome? Outcome,
    string? Facts,
    bool InstructionsDetected,
    ScrubCounts OutputScrubbed,
    StepUsage Usage,
    int Calls = 1,
    bool InvalidAnswer = false)
{
    public static ContextExtractionResult WithFacts(string facts, StepUsage usage, bool instructionsDetected = false, ScrubCounts scrubbed = default, int calls = 1) =>
        new(ExtractionStatus.Succeeded, ContextOutcome.Facts, facts, instructionsDetected, scrubbed, usage, calls);

    public static ContextExtractionResult NoFacts(StepUsage usage, bool instructionsDetected = false, ScrubCounts scrubbed = default, int calls = 1) =>
        new(ExtractionStatus.Succeeded, ContextOutcome.NoFacts, null, instructionsDetected, scrubbed, usage, calls);

    public static ContextExtractionResult Declined(StepUsage usage, int calls = 1) =>
        new(ExtractionStatus.Declined, null, null, false, default, usage, calls);

    /// <summary>A failure. <paramref name="usage"/> is what the provider billed for answers that could not be used.</summary>
    public static ContextExtractionResult Failed(ExtractionStatus status, int calls = 1, StepUsage usage = default) =>
        new(status, null, null, false, default, usage, calls);

    /// <summary>The model answered but the answer broke the schema (or was cut off twice). Billed; the runner decides whether it is retried (ADR-0026).</summary>
    public static ContextExtractionResult Invalid(StepUsage usage, int calls = 1) =>
        new(ExtractionStatus.PermanentFailure, null, null, false, default, usage, calls, InvalidAnswer: true);
}

/// <summary>Turns text into a vector. The only place that talks to the embedding provider.</summary>
public interface ITextEmbeddingProvider
{
    /// <summary>The model id; stored with every vector, vectors of different models are never compared.</summary>
    string ModelId { get; }

    /// <summary>The number of dimensions (1536).</summary>
    int Dimensions { get; }

    /// <summary>Embeds the text. Throws when the provider fails (the trigger is retried).</summary>
    Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken);
}

/// <summary>Reads Main's listing state documents (<c>listing-state</c> container).</summary>
public interface IListingStateReader
{
    /// <summary>Reads and parses the current document with the given blob name (at most 64 KB).</summary>
    Task<StateDocumentRead> ReadAsync(string blobName, CancellationToken cancellationToken);

    /// <summary>
    /// Asks only for the properties of the blob (no download): whether it exists and whether it is an erasure tombstone (metadata <c>version</c> equals
    /// <see cref="ListingStateV1.ErasedVersion"/>) or a purge tombstone (<see cref="ListingStateV1.PurgedVersion"/>). Used by the late-result guard (ADR-0038, ADR-0039). Throws for any storage error except "not found".
    /// </summary>
    Task<StateExistence> GetStateAsync(string blobName, CancellationToken cancellationToken);
}

/// <summary>What the state blob of a listing is right now.</summary>
public enum StateExistence
{
    /// <summary>Any ordinary document (the default: a listing is only ever purged on positive evidence of an erasure).</summary>
    Present,

    /// <summary>No blob: the erasure finished (or the listing never had one).</summary>
    Missing,

    /// <summary>An erasure tombstone: the account was erased.</summary>
    Erased,

    /// <summary>A purge tombstone: Main deleted the listing for good (ADR-0039); the author's call counters stay.</summary>
    Purged,
}

/// <summary>The outcome of removing an erasure tombstone.</summary>
public enum StateDeleteResult
{
    /// <summary>The blob was deleted.</summary>
    Deleted,

    /// <summary>There was no such blob (a repeated delivery, or another run finished first).</summary>
    AlreadyGone,

    /// <summary>The blob changed since it was read (a newer document replaced it); it was left alone.</summary>
    Changed,

    /// <summary>The identity may not delete in this container (the role of INFRA-018 is not applied yet); the blob stays. Never throws.</summary>
    Forbidden,
}

/// <summary>Deletes a processed erasure tombstone from <c>listing-state</c> (ADR-0038). The only deletion this service does in that container.</summary>
public interface IListingStateRemover
{
    /// <summary>
    /// Deletes the blob when its ETag still equals <paramref name="etag"/> (<c>If-Match</c>; any when <see langword="null"/>). 404 is
    /// <see cref="StateDeleteResult.AlreadyGone"/>, 412 <see cref="StateDeleteResult.Changed"/>, 403 <see cref="StateDeleteResult.Forbidden"/>; other errors throw.
    /// </summary>
    Task<StateDeleteResult> DeleteIfUnchangedAsync(string blobName, string? etag, CancellationToken cancellationToken);
}

/// <summary>Lists the erasure tombstones still present in <c>listing-state</c> (storage only, never the database).</summary>
public interface IErasureTombstoneLister
{
    /// <summary>The blob names whose metadata <c>version</c> is at least <see cref="ListingStateV1.PurgedVersion"/> (an erasure or a purge tombstone).</summary>
    Task<ErasureTombstoneList> ListAsync(CancellationToken cancellationToken);
}

/// <summary>The erasure tombstones found.</summary>
/// <param name="BlobNames">The blob names (<c>{32 hex}.json</c>).</param>
/// <param name="Truncated"><see langword="true"/> when the page cap was reached before the listing ended; the rest is picked up the next day.</param>
public sealed record ErasureTombstoneList(IReadOnlyList<string> BlobNames, bool Truncated);

/// <summary>How a state document read ended.</summary>
public enum StateReadStatus
{
    Read,
    NotFound,
    Invalid,
}

/// <summary>The result of reading a state document.</summary>
/// <param name="Status">Read, not found, or invalid (too large, not JSON).</param>
/// <param name="Document">The document, for <see cref="StateReadStatus.Read"/>.</param>
/// <param name="ETag">The ETag of the blob that was read (for a conditional delete of an erasure tombstone), when known.</param>
public sealed record StateDocumentRead(StateReadStatus Status, ListingStateV1? Document, string? ETag = null);

/// <summary>Reads photo bytes from the private <c>photos</c> container.</summary>
public interface IPhotoReader
{
    /// <summary>
    /// Reads the full-size photo, or its thumbnail when the full one is larger than <paramref name="maxBytes"/>. <see langword="null"/>
    /// when the photo does not exist (a removed photo whose document is newer is not an error).
    /// </summary>
    Task<byte[]?> ReadAsync(string fullBlobName, int maxBytes, CancellationToken cancellationToken);
}

/// <summary>Writes and removes the result documents (<c>ai-results</c> container).</summary>
public interface IAiResultsWriter
{
    /// <summary>Writes <c>matches/{listingId:N}.json</c>.</summary>
    Task WriteMatchesAsync(ListingMatchesV1 document, CancellationToken cancellationToken);

    /// <summary>Deletes <c>matches/{listingId:N}.json</c> (and <c>flags/...</c>); no error when it does not exist.</summary>
    Task DeleteResultsAsync(Guid listingId, CancellationToken cancellationToken);
}

/// <summary>The marker blob <c>ai-control/next-due.json</c>: tells the daily run whether the database must be opened at all.</summary>
public interface IMaintenanceMarker
{
    /// <summary>The earliest time work is due; <see langword="null"/> when the marker does not exist.</summary>
    Task<DateTimeOffset?> GetNextDueAsync(CancellationToken cancellationToken);

    /// <summary>Records that work is due at <paramref name="due"/>; keeps the earlier time when one is already set.</summary>
    Task SetNextDueAsync(DateTimeOffset due, CancellationToken cancellationToken);

    /// <summary>Sets the marker to exactly <paramref name="due"/>, also when an earlier time is set (the daily run, which has just looked at the database).</summary>
    Task ReplaceAsync(DateTimeOffset due, CancellationToken cancellationToken);

    /// <summary>Removes the marker.</summary>
    Task ClearAsync(CancellationToken cancellationToken);
}

/// <summary>Lists and removes the Event Grid dead letters (container <c>eventgrid-deadletter</c>).</summary>
public interface IDeadLetterReader
{
    /// <summary>The dead-letter blobs, each with the state document names its events point at.</summary>
    Task<IReadOnlyList<DeadLetter>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Deletes a dead-letter blob once its documents were replayed.</summary>
    Task DeleteAsync(string blobName, CancellationToken cancellationToken);
}

/// <summary>One dead-letter blob.</summary>
/// <param name="BlobName">The dead-letter blob name.</param>
/// <param name="StateBlobNames">The names (<c>{32 hex}.json</c>) of the listing state documents its events were about.</param>
public sealed record DeadLetter(string BlobName, IReadOnlyList<string> StateBlobNames);

/// <summary>The usage of one UTC day.</summary>
/// <param name="ClaudeCalls">Model calls made.</param>
/// <param name="CostMicroUsd">Estimated cost in millionths of a US dollar.</param>
public readonly record struct DailyUsageSnapshot(int ClaudeCalls, long CostMicroUsd);

/// <summary>Saves the tracked changes of the repository.</summary>
public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>The AI database. Aggregate reads are tracked (a later <see cref="IUnitOfWork.SaveChangesAsync"/> writes them); counters and leases are atomic SQL.</summary>
public interface IAiRepository
{
    /// <summary>
    /// Forgets everything the repository has tracked. Called where no change is pending (the start of a trigger and of every chain cycle), so the
    /// next <see cref="GetListingAsync"/> reads the row as it is now - another invocation may have changed it meanwhile.
    /// </summary>
    void ResetTracking();

    /// <summary>Loads the listing with photos, traits (with colours), embedding and work row; <see langword="null"/> when unknown.</summary>
    Task<AiListing?> GetListingAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary>Starts tracking a new listing.</summary>
    void AddListing(AiListing listing);

    /// <summary>Deletes every row of the listing (photos, steps, traits, embedding, work); nothing happens when it does not exist.</summary>
    Task DeleteListingAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary>All cached steps of the listing's photos.</summary>
    Task<IReadOnlyList<PhotoStep>> GetStepsAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary>Starts tracking a new step.</summary>
    void AddStep(PhotoStep photoStep);

    /// <summary>Deletes a stored step at once (a step whose result can no longer be read, so its slot in the unique key is free for the new one).</summary>
    Task DeleteStepAsync(PhotoStep photoStep, CancellationToken cancellationToken);

    /// <summary>
    /// True when the last trigger for this listing was not carried through: the listing has no work row yet, a requested version is not
    /// processed, or the stored <paramref name="sourceVersion"/> is newer than the processed one.
    /// </summary>
    Task<bool> HasUnfinishedWorkAsync(Guid listingId, long sourceVersion, CancellationToken cancellationToken);

    /// <summary>Raises <c>RequestedVersion</c> to <paramref name="version"/> (never lowers it).</summary>
    Task RequestVersionAsync(Guid listingId, long version, CancellationToken cancellationToken);

    /// <summary>Takes the lease when it is free or expired; <see langword="false"/> when another invocation holds it.</summary>
    Task<bool> TryAcquireLeaseAsync(Guid listingId, Guid owner, DateTimeOffset now, TimeSpan duration, CancellationToken cancellationToken);

    /// <summary>Extends the lease of the owner.</summary>
    Task RenewLeaseAsync(Guid listingId, Guid owner, DateTimeOffset now, TimeSpan duration, CancellationToken cancellationToken);

    /// <summary>The newest requested version of the listing (0 when there is no work row).</summary>
    Task<long> GetRequestedVersionAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary>
    /// Records <paramref name="processedVersion"/> and releases the lease, but only when no newer version was requested meanwhile.
    /// Returns <see langword="false"/> when the lease was kept because the requested version moved (the owner runs again).
    /// </summary>
    Task<bool> TryReleaseLeaseAsync(Guid listingId, Guid owner, long processedVersion, CancellationToken cancellationToken);

    /// <summary>Gives the lease up after a failure without recording progress, so the next delivery can take over at once.</summary>
    Task AbandonLeaseAsync(Guid listingId, Guid owner, CancellationToken cancellationToken);

    /// <summary>Counts one Claude call for <paramref name="day"/> unless <paramref name="cap"/> is reached (atomic).</summary>
    Task<bool> TryReserveClaudeCallAsync(DateOnly day, int cap, CancellationToken cancellationToken);

    /// <summary>Adds the tokens and cost of a finished call to the day's usage.</summary>
    Task AddClaudeUsageAsync(DateOnly day, StepUsage usage, CancellationToken cancellationToken);

    /// <summary>The model calls and the estimated cost of a UTC day so far (zero when nothing was recorded).</summary>
    Task<DailyUsageSnapshot> GetDailyUsageAsync(DateOnly day, CancellationToken cancellationToken);

    /// <summary>Counts one embedding call.</summary>
    Task AddEmbeddingCallAsync(DateOnly day, CancellationToken cancellationToken);

    /// <summary>
    /// Counts one model call for the author unless <paramref name="cap"/> calls were already counted in the 24 hours before <paramref name="now"/>.
    /// One atomic statement (check and insert under a range lock), so parallel invocations cannot overshoot; the rows outlive the listing.
    /// </summary>
    Task<bool> TryReserveAuthorCallAsync(byte[] authorRef, DateTimeOffset now, int cap, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes every call row of the author reference (account erasure, ADR-0038). Returns the number of rows removed; nothing happens when there are none.
    /// </summary>
    Task<int> DeleteAuthorCallsAsync(byte[] authorRef, CancellationToken cancellationToken);

    /// <summary>Takes back the author's call reserved at <paramref name="reservedAt"/> (a later cap refused the call, so none was made).</summary>
    Task ReleaseAuthorCallAsync(byte[] authorRef, DateTimeOffset reservedAt, CancellationToken cancellationToken);

    /// <summary>The time of the author's oldest counted call after <paramref name="since"/>; <see langword="null"/> when there is none.</summary>
    Task<DateTimeOffset?> GetOldestAuthorCallAsync(byte[] authorRef, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>Counts <paramref name="extra"/> more calls, unconditionally, for the day and for the author (retries that were billed after the first reservation).</summary>
    Task AddExtraCallsAsync(DateOnly day, byte[] authorRef, DateTimeOffset now, int extra, CancellationToken cancellationToken);

    /// <summary>Listings whose <c>PurgeAfter</c> has passed.</summary>
    Task<IReadOnlyList<Guid>> GetPurgeDueAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Active listings with a Pending photo, a Deferred or Failed photo that is due, or unfinished work (a requested version not processed
    /// and no live lease - a crashed owner), oldest first.
    /// </summary>
    Task<IReadOnlyList<Guid>> GetResumableAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The earliest time anything is due (a deferred photo or a purge); <see langword="null"/> when nothing waits.</summary>
    Task<DateTimeOffset?> GetNextDueAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Up to <paramref name="take"/> Active listings after <paramref name="after"/> in listing-id order (database order), with the id of their stored
    /// embedding. Read only, ids only (the rescoring sweep, FEAT-032).
    /// </summary>
    Task<IReadOnlyList<RescoreListing>> GetRescoreListingsAsync(Guid? after, int take, CancellationToken cancellationToken);
}

/// <summary>What the document of a counterpart needs of its listing (FEAT-017).</summary>
public sealed record CounterpartDocRow(Guid ListingId, long SourceVersion, AnalysisState AnalysisState, ListingNotice Notice, string? EmbeddingModelId, AiListingStatus Status);

/// <summary>
/// The strong traits of listings (size and colours with their confidences) for the trait-conflict rule (FEAT-032). Read only; one bounded batch,
/// no round trip per listing. A listing without stored traits is simply missing from the answer.
/// </summary>
public interface IMatchTraitSource
{
    /// <summary>The traits of the given listings (at most the own listing plus <c>Matching:TopK</c> candidates).</summary>
    Task<IReadOnlyDictionary<Guid, AiAnalysis.Application.Matching.ConflictTraits>> GetAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken);
}

/// <summary>
/// The progress of the rescoring sweep (FEAT-032, ADR-0042), kept in the control blob <c>ai-control/match-scoring.json</c>: storage only, so the daily
/// run can tell whether a sweep is due without opening the database.
/// </summary>
/// <param name="Fingerprint">The scoring fingerprint the sweep works toward (<c>ScoringFingerprint</c>).</param>
/// <param name="Phase">1 = re-embed listings whose embedding id is old, 2 = match every Active listing again.</param>
/// <param name="Cursor">The last listing id handled in the phase (listings are visited in id order); <see langword="null"/> at the start.</param>
/// <param name="Completed">True when both phases finished for <paramref name="Fingerprint"/>.</param>
/// <param name="UpdatedAt">When the state was written (UTC).</param>
/// <param name="Failed">How often each listing failed in this sweep (a listing that reached the cap is skipped from then on, so one poison listing cannot keep the sweep open); <see langword="null"/> when none failed.</param>
/// <param name="Phase1Open">True when phase 1 ended with a failed listing below the cap: the next run goes back to phase 1 at <paramref name="Phase1Cursor"/> before phase 2.</param>
/// <param name="Phase1Cursor">Where phase 1 starts again when <paramref name="Phase1Open"/> (everything before it is done); <see langword="null"/> = from the start.</param>
public sealed record ScoringControlState(string Fingerprint, int Phase, Guid? Cursor, bool Completed, DateTimeOffset UpdatedAt, IReadOnlyDictionary<Guid, int>? Failed = null, bool Phase1Open = false, Guid? Phase1Cursor = null);

/// <summary>The control blob of the rescoring sweep. Only the daily maintenance run writes it.</summary>
public interface IScoringControlStore
{
    /// <summary>The recorded state; <see langword="null"/> when there is none (or it is unreadable: the sweep then runs).</summary>
    Task<ScoringControlState?> ReadAsync(CancellationToken cancellationToken);

    /// <summary>Replaces the state.</summary>
    Task WriteAsync(ScoringControlState state, CancellationToken cancellationToken);
}

/// <summary>An Active listing as the rescoring sweep sees it.</summary>
/// <param name="ListingId">The listing.</param>
/// <param name="EmbeddingId">The id of its stored embedding; <see langword="null"/> when it has none.</param>
public sealed record RescoreListing(Guid ListingId, string? EmbeddingId);

/// <summary>The stored pairs (<c>ai.MatchCandidates</c>). Derived data; every method is a bounded, batched statement (no round trip per row).</summary>
public interface IMatchRepository
{
    /// <summary>The pairs a listing is in, on either side.</summary>
    Task<IReadOnlyList<MatchCandidate>> GetPairsOfAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary>Inserts new pairs and updates the result of existing ones, in one save.</summary>
    Task UpsertAsync(IReadOnlyList<MatchCandidate> pairs, CancellationToken cancellationToken);

    /// <summary>Deletes the given pairs (Lost id, Found id) in one save.</summary>
    Task DeleteAsync(IReadOnlyCollection<(Guid Lost, Guid Found)> pairs, CancellationToken cancellationToken);

    /// <summary>Deletes every pair of a listing and returns the other side of each.</summary>
    Task<IReadOnlyList<Guid>> DeletePairsOfAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary>The best <paramref name="take"/> pairs of each listing by score (best first, ties by counterpart id).</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<MatchCandidate>>> GetTopPairsAsync(IReadOnlyCollection<Guid> listingIds, int take, CancellationToken cancellationToken);

    /// <summary>The facts the result document of the given listings needs (listings that do not exist are missing from the answer).</summary>
    Task<IReadOnlyList<CounterpartDocRow>> GetProjectionRowsAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken);
}
