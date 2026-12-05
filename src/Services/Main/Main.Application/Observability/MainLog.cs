using Main.Application.Email;
using Main.Application.Listings.Retention;
using Microsoft.Extensions.Logging;

namespace Main.Application.Observability;

/// <summary>
/// The log events of the Main service (EventIds 8101 to 8601, design section 8). Source generated. The templates take ids, counts and
/// codes only: never an email, a phone number, coordinates, a description, a comment, a reason text, a file name or a token.
/// </summary>
public static partial class MainLog
{
    /// <summary>The listing was created (id, owner subject, number of photos).</summary>
    [LoggerMessage(EventId = 8101, Level = LogLevel.Information, Message = "Listing {ListingId} created by {UserId} with {PhotoCount} photos.")]
    public static partial void ListingCreated(ILogger logger, Guid listingId, Guid userId, int photoCount);

    /// <summary>A photo was rejected (a reason code and the size in bytes - never the file name).</summary>
    [LoggerMessage(EventId = 8102, Level = LogLevel.Information, Message = "Photo rejected: {Reason}, {Bytes} bytes.")]
    public static partial void PhotoRejected(ILogger logger, string reason, long bytes);

    /// <summary>Photos uploaded for a listing that was not saved could not all be deleted (ids only; they are never served).</summary>
    [LoggerMessage(EventId = 8201, Level = LogLevel.Warning, Message = "Blob cleanup failed for photo {PhotoId} of listing {ListingId} ({ExceptionType}).")]
    public static partial void BlobCleanupFailed(ILogger logger, Guid listingId, Guid photoId, string exceptionType);

    /// <summary>The creation failed after the photos were processed (the cause is a dependency, not the input).</summary>
    [LoggerMessage(EventId = 8202, Level = LogLevel.Error, Message = "Creating a listing for {UserId} failed ({ExceptionType}).")]
    public static partial void CreateFailed(ILogger logger, Guid userId, string exceptionType);

    /// <summary>The author changed a listing (what was done as a code - edited, closed, reopened, deleted - and ids only).</summary>
    [LoggerMessage(EventId = 8103, Level = LogLevel.Information, Message = "Listing {ListingId} {Action} by {UserId}.")]
    public static partial void ListingChanged(ILogger logger, Guid listingId, Guid userId, string action);

    /// <summary>The signing keys of Auth could not be fetched (exception type only).</summary>
    [LoggerMessage(EventId = 8301, Level = LogLevel.Warning, Message = "The Auth signing keys could not be refreshed ({ExceptionType}).")]
    public static partial void JwksRefreshFailed(ILogger logger, string exceptionType);

    /// <summary>A request failed because the database could not be used (exception type only, never the message, which can name the server).</summary>
    [LoggerMessage(EventId = 8401, Level = LogLevel.Error, Message = "A request failed because the database was unavailable ({ExceptionType}).")]
    public static partial void DataAccessFailed(ILogger logger, string exceptionType);

    /// <summary>A request was answered 429 (policy name only).</summary>
    [LoggerMessage(EventId = 8302, Level = LogLevel.Information, Message = "Rate limit {Policy} exceeded.")]
    public static partial void RateLimited(ILogger logger, string policy);

    /// <summary>Auth could not confirm the caller's staff role (a cause code only: timeout, connection-failed, server-error, invalid-response).</summary>
    [LoggerMessage(EventId = 8402, Level = LogLevel.Warning, Message = "The staff role could not be checked with Auth ({Cause}).")]
    public static partial void StaffRoleCheckFailed(ILogger logger, string cause);

    /// <summary>A moderator removed a listing (ids only - the reason text is never logged).</summary>
    [LoggerMessage(EventId = 8501, Level = LogLevel.Information, Message = "Listing {ListingId} removed by moderator {ActorId}; {ResolvedReports} reports resolved.")]
    public static partial void ListingRemoved(ILogger logger, Guid listingId, Guid actorId, int resolvedReports);

    /// <summary>A moderator restored a listing.</summary>
    [LoggerMessage(EventId = 8502, Level = LogLevel.Information, Message = "Listing {ListingId} restored by moderator {ActorId} as {ResultingStatus} (active limit applied: {CappedToClosed}); {ResolvedReports} reports resolved.")]
    public static partial void ListingRestored(ILogger logger, Guid listingId, Guid actorId, int resolvedReports, string resultingStatus, bool cappedToClosed);

    /// <summary>A moderator dismissed the open reports of a listing.</summary>
    [LoggerMessage(EventId = 8503, Level = LogLevel.Information, Message = "Reports of listing {ListingId} dismissed by moderator {ActorId}; {ResolvedReports} reports resolved.")]
    public static partial void ReportsDismissed(ILogger logger, Guid listingId, Guid actorId, int resolvedReports);

    /// <summary>A signed-in caller without the staff role asked for a moderation resource (subject and route template only).</summary>
    [LoggerMessage(EventId = 8504, Level = LogLevel.Warning, Message = "Moderation access denied for {UserId} on {Route}.")]
    public static partial void ModerationAccessDenied(ILogger logger, string userId, string route);

    /// <summary>A moderation action failed because a dependency was unavailable (exception type only).</summary>
    [LoggerMessage(EventId = 8505, Level = LogLevel.Error, Message = "A moderation action on listing {ListingId} failed ({ExceptionType}).")]
    public static partial void ModerationFailed(ILogger logger, Guid listingId, string exceptionType);

    /// <summary>A user reported a listing (ids and the reason code only - never the comment).</summary>
    [LoggerMessage(EventId = 8601, Level = LogLevel.Information, Message = "Listing {ListingId} reported by {ReporterId} ({Reason}).")]
    public static partial void ListingReported(ILogger logger, Guid listingId, Guid reporterId, Main.Domain.Moderation.ReportReason reason);

    /// <summary>Filing a report failed because a dependency was unavailable (exception type only).</summary>
    [LoggerMessage(EventId = 8602, Level = LogLevel.Error, Message = "Filing a report by {ReporterId} failed ({ExceptionType}).")]
    public static partial void ReportFailed(ILogger logger, Guid reporterId, string exceptionType);

    /// <summary>An account was erased (FEAT-010): the pseudonymous user id and counts only.</summary>
    [LoggerMessage(EventId = 8701, Level = LogLevel.Information, Message = "User {UserId} erased: {Listings} listings, {FoldersPending} photo folders still pending.")]
    public static partial void UserErased(ILogger logger, Guid userId, int listings, int foldersPending);

    /// <summary>A photo folder of an erased listing could not be deleted from Blob (ids and exception type only); the retrier repeats it.</summary>
    [LoggerMessage(EventId = 8702, Level = LogLevel.Warning, Message = "Deleting the photo folder of erased listing {ListingId} failed ({ExceptionType}).")]
    public static partial void PhotoFolderErasureFailed(ILogger logger, Guid listingId, string exceptionType);

    /// <summary>
    /// Photo folders still wait for deletion (count and age of the oldest request). Information while young, Warning after
    /// <c>Erasure:WarnAfter</c>, Error after <c>Erasure:ErrorAfter</c> (the 30-day guarantee is at risk).
    /// </summary>
    [LoggerMessage(EventId = 8703, Message = "{Count} photo folders of erased listings are still pending; the oldest was requested {OldestAgeHours} hours ago.")]
    public static partial void PhotoFolderErasurePending(ILogger logger, LogLevel level, int count, long oldestAgeHours);

    /// <summary>A write with the still-valid token of an erased account was refused (user id and an operation code only).</summary>
    [LoggerMessage(EventId = 8704, Level = LogLevel.Warning, Message = "Write refused for erased account {UserId} ({Operation}).")]
    public static partial void ErasedAccountWriteRefused(ILogger logger, Guid userId, string operation);

    /// <summary>An e-mail was handed to the provider (message id, kind and attempt number; never the address).</summary>
    [LoggerMessage(EventId = 8801, Level = LogLevel.Information, Message = "E-mail {ItemId} of kind {Kind} sent (attempt {Attempt}).")]
    public static partial void EmailSent(ILogger logger, Guid itemId, string kind, int attempt);

    /// <summary>A send failed for now; it is retried (message id, kind, a failure code and the wait in seconds).</summary>
    [LoggerMessage(EventId = 8802, Level = LogLevel.Warning, Message = "E-mail {ItemId} of kind {Kind} failed ({Code}) at attempt {Attempt}; next attempt in {RetryInSeconds} s.")]
    public static partial void EmailFailed(ILogger logger, Guid itemId, string kind, string code, int attempt, int retryInSeconds);

    /// <summary>A send failed for good; the row is kept as a record (message id, kind and a failure code).</summary>
    [LoggerMessage(EventId = 8803, Level = LogLevel.Error, Message = "E-mail {ItemId} of kind {Kind} failed permanently ({Code}).")]
    public static partial void EmailFailedPermanently(ILogger logger, Guid itemId, string kind, string code);

    /// <summary>The provider asked to slow down; all sending pauses (the wait in seconds).</summary>
    [LoggerMessage(EventId = 8804, Level = LogLevel.Warning, Message = "The e-mail provider asked to slow down; sending pauses for {RetryInSeconds} s.")]
    public static partial void EmailThrottled(ILogger logger, int retryInSeconds);

    /// <summary>An e-mail was dropped without sending because it can no longer be sent (a reason code: author-erased, counterpart-erased, request-ended (gone, or no longer in the state the mail announces), unsupported-kind).</summary>
    [LoggerMessage(EventId = 8805, Level = LogLevel.Information, Message = "E-mail {ItemId} of kind {Kind} dropped ({Cause}).")]
    public static partial void EmailDropped(ILogger logger, Guid itemId, string kind, string cause);

    /// <summary>E-mails wait in the outbox (count and the age of the oldest in minutes). Information while young, Warning after one hour.</summary>
    [LoggerMessage(EventId = 8806, Message = "{Count} e-mails are waiting in the outbox; the oldest was queued {OldestAgeMinutes} minutes ago.")]
    public static partial void EmailsPending(ILogger logger, LogLevel level, int count, long oldestAgeMinutes);

    /// <summary>A dispatcher no longer held the lease of an e-mail when it wanted to record the result (the row was taken again or removed); nothing was changed.</summary>
    [LoggerMessage(EventId = 8807, Level = LogLevel.Warning, Message = "E-mail {ItemId} of kind {Kind}: the lease was lost, the result was not recorded.")]
    public static partial void EmailLeaseLost(ILogger logger, Guid itemId, string kind);

    /// <summary>A dispatcher pass ran into its time cap; the rest of the claimed e-mails wait for their leases.</summary>
    [LoggerMessage(EventId = 8808, Level = LogLevel.Warning, Message = "The e-mail dispatcher pass reached its time cap; the unsent e-mails wait for the next pass.")]
    public static partial void EmailPassCutOff(ILogger logger);

    // Contact requests (FEAT-011, EventIds 8811-8830). Ids, counts and codes only: never an address, a listing title or a body.

    /// <summary>A contact request was sent (request id, requester, target listing; the author is not logged next to the requester).</summary>
    [LoggerMessage(EventId = 8811, Level = LogLevel.Information, Message = "Contact request {RequestId} sent by {UserId} about listing {ListingId} with {AttachmentCount} attached listings.")]
    public static partial void ContactRequestCreated(ILogger logger, Guid requestId, Guid userId, Guid listingId, int attachmentCount);

    /// <summary>A contact request was refused by a rule (the stable problem code).</summary>
    [LoggerMessage(EventId = 8812, Level = LogLevel.Information, Message = "Contact request by {UserId} refused ({Code}).")]
    public static partial void ContactRequestRefused(ILogger logger, Guid userId, string code);

    /// <summary>A contact request operation failed because a dependency was unavailable (exception type only).</summary>
    [LoggerMessage(EventId = 8813, Level = LogLevel.Error, Message = "A contact request operation for {UserId} failed ({ExceptionType}).")]
    public static partial void ContactRequestFailed(ILogger logger, Guid userId, string exceptionType);

    /// <summary>An Open request past its expiry was stored as Expired by a write that met it.</summary>
    [LoggerMessage(EventId = 8814, Level = LogLevel.Information, Message = "Contact request {RequestId} stored as expired.")]
    public static partial void ContactRequestExpired(ILogger logger, Guid requestId);

    /// <summary>The requester withdrew an Open request (the author is not told, A5).</summary>
    [LoggerMessage(EventId = 8815, Level = LogLevel.Information, Message = "Contact request {RequestId} withdrawn by {UserId}.")]
    public static partial void ContactRequestWithdrawn(ILogger logger, Guid requestId, Guid userId);

    /// <summary>Open requests were cancelled because a listing left Active (listing id, why as a code, how many).</summary>
    [LoggerMessage(EventId = 8816, Level = LogLevel.Information, Message = "Listing {ListingId} left Active: {Count} contact requests cancelled ({CancelReason}).")]
    public static partial void ContactRequestsCancelled(ILogger logger, Guid listingId, int count, Main.Domain.ContactRequests.CancelReason cancelReason);

    /// <summary>Accepted contact requests about a listing were deleted because its owner deleted the listing (BR-8).</summary>
    [LoggerMessage(EventId = 8817, Level = LogLevel.Information, Message = "Listing {ListingId} deleted: {Count} accepted contact requests removed.")]
    public static partial void AcceptedContactRequestsRemoved(ILogger logger, Guid listingId, int count);

    /// <summary>An account erasure removed contact requests and pending e-mails (counts only).</summary>
    [LoggerMessage(EventId = 8818, Level = LogLevel.Information, Message = "User {UserId} erased: {Requests} contact requests, {PendingMails} pending e-mails removed, {NeutralMails} neutral e-mails queued.")]
    public static partial void ContactDataErased(ILogger logger, Guid userId, int requests, int pendingMails, int neutralMails);

    /// <summary>The author accepted a request (consent time stored, two e-mails queued).</summary>
    [LoggerMessage(EventId = 8819, Level = LogLevel.Information, Message = "Contact request {RequestId} accepted by {UserId}.")]
    public static partial void ContactRequestAccepted(ILogger logger, Guid requestId, Guid userId);

    /// <summary>The author declined a request (the requester is told only that it was not accepted).</summary>
    [LoggerMessage(EventId = 8820, Level = LogLevel.Information, Message = "Contact request {RequestId} declined by {UserId}.")]
    public static partial void ContactRequestDeclined(ILogger logger, Guid requestId, Guid userId);

    /// <summary>An accept found the target or every attached listing no longer Active: the request was cancelled instead (safety net).</summary>
    [LoggerMessage(EventId = 8821, Level = LogLevel.Information, Message = "Contact request {RequestId} cancelled at the answer of its author ({CancelReason}).")]
    public static partial void ContactRequestCancelledAtAnswer(ILogger logger, Guid requestId, Main.Domain.ContactRequests.CancelReason cancelReason);

    /// <summary>The expiry worker stored overdue requests as Expired (count only).</summary>
    [LoggerMessage(EventId = 8822, Level = LogLevel.Information, Message = "{Count} contact requests expired by the expiry worker.")]
    public static partial void ContactRequestsExpiredByWorker(ILogger logger, int count);

    /// <summary>The expiry worker purged finished requests that were not accepted and permanently failed e-mail rows (counts only).</summary>
    [LoggerMessage(EventId = 8823, Level = LogLevel.Information, Message = "Purged {Requests} finished contact requests and {FailedMails} failed e-mail rows older than the retention period.")]
    public static partial void ContactDataPurged(ILogger logger, int requests, int failedMails);

    /// <summary>A contact call was refused because the caller's e-mail address is not verified (user id and action only; FEAT-013).</summary>
    [LoggerMessage(EventId = 8824, Level = LogLevel.Information, Message = "Contact {Action} by {UserId} refused: the e-mail address is not verified.")]
    public static partial void ContactRefusedEmailNotVerified(ILogger logger, Guid userId, string action);
    /// <summary>The chip lookup after a save failed (listing id and exception type only; the listing was saved and the answer is "no match").</summary>
    [LoggerMessage(EventId = 8772, Level = LogLevel.Warning, Message = "The chip lookup for listing {ListingId} failed ({ExceptionType}).")]
    public static partial void ChipLookupFailed(ILogger logger, Guid listingId, string exceptionType);

    /// <summary>The post-save lookup found a live chip match (the saved listing id and one counterpart id only, never the chip number; FEAT-022).</summary>
    [LoggerMessage(EventId = 8775, Level = LogLevel.Information, Message = "Listing {ListingId} has a chip match with listing {CounterpartListingId}.")]
    public static partial void ChipMatchFound(ILogger logger, Guid listingId, Guid counterpartListingId);

    /// <summary>A lost chip match refreshed its counterparts (ids and a count only).</summary>
    [LoggerMessage(EventId = 8773, Level = LogLevel.Debug, Message = "Listing {ListingId} lost a chip match; {Count} counterparts were refreshed.")]
    public static partial void ChipFanOutDone(ILogger logger, Guid listingId, int count);

    /// <summary>More counterparts than the cap exist; the rest refresh at their next change (the cap only).</summary>
    [LoggerMessage(EventId = 8774, Level = LogLevel.Warning, Message = "A lost chip match has more counterparts than the cap of {Cap}; the rest are not refreshed now.")]
    public static partial void ChipFanOutCapped(ILogger logger, int cap);

    /// <summary>A result document of the AI service could not be used (a cause code only: invalid-json, schema, listing-mismatch, too-large, timeout, storage).</summary>
    [LoggerMessage(EventId = 8781, Level = LogLevel.Warning, Message = "The result document of listing {ListingId} could not be used ({Cause}).")]
    public static partial void ResultDocumentInvalid(ILogger logger, Guid listingId, string cause);

    /// <summary>One pass of the match-mail planner (counts only; FEAT-025).</summary>
    [LoggerMessage(EventId = 8830, Level = LogLevel.Information, Message = "Match mail pass: {Documents} documents, {Created} notices created, {Queued} queued, {Skipped} skipped, {Carried} carried.")]
    public static partial void MatchPassDone(ILogger logger, int documents, int created, int queued, int skipped, int carried);

    /// <summary>A match notice was skipped (ids, source and reason code only).</summary>
    [LoggerMessage(EventId = 8831, Level = LogLevel.Debug, Message = "Match notice for listing {ListingId} and counterpart {CounterpartListingId} skipped ({Source}, code {SkipCode}).")]
    public static partial void MatchNoticeSkipped(ILogger logger, Guid listingId, Guid counterpartListingId, string source, string skipCode);

    /// <summary>A recipient has notices that stay pending over a cap (recipient id and a count only).</summary>
    [LoggerMessage(EventId = 8832, Level = LogLevel.Information, Message = "{Count} match notices of user {UserId} stay pending over a limit.")]
    public static partial void MatchNoticesCarried(ILogger logger, Guid userId, int count);

    /// <summary>A chip match mail was queued (listing ids only, never the chip number; abuse visibility).</summary>
    [LoggerMessage(EventId = 8833, Level = LogLevel.Information, Message = "Chip match mail queued for listing {ListingId} (counterpart {CounterpartListingId}).")]
    public static partial void ChipMatchMailQueued(ILogger logger, Guid listingId, Guid counterpartListingId);

    /// <summary>Listing or reading the AI result documents failed (a cause code only).</summary>
    [LoggerMessage(EventId = 8834, Level = LogLevel.Warning, Message = "The match mail scan failed ({Cause}).")]
    public static partial void MatchScanFailed(ILogger logger, string cause);

    /// <summary>The go-live baseline was recorded: existing pairs will not be mailed.</summary>
    [LoggerMessage(EventId = 8835, Level = LogLevel.Information, Message = "Match mail baseline recorded: {Count} existing pairs will not be mailed.")]
    public static partial void MatchBaselineRecorded(ILogger logger, int count);

    /// <summary>A planner pass failed (the exception type only); it is repeated after the first backoff step.</summary>
    [LoggerMessage(EventId = 8836, Level = LogLevel.Warning, Message = "The match mail planner pass failed ({ExceptionType}).")]
    public static partial void MatchPlannerFailed(ILogger logger, string exceptionType);

    /// <summary>A user changed the AI-match e-mail choice (user id and the new value).</summary>
    [LoggerMessage(EventId = 8837, Level = LogLevel.Information, Message = "User {UserId} set AI-match e-mails to {Enabled}.")]
    public static partial void AiMatchEmailsChanged(ILogger logger, Guid userId, bool enabled);

    /// <summary>Publishing a listing was refused because the caller's e-mail address is not verified (user id only; FEAT-028, US-6).</summary>
    [LoggerMessage(EventId = 8838, Level = LogLevel.Information, Message = "Listing create by {UserId} refused: the e-mail address is not verified.")]
    public static partial void ListingCreateRefusedEmailNotVerified(ILogger logger, Guid userId);

    // Listing purge and retention (FEAT-028, EventIds 8840-8849). Ids, counts and codes only: never a title, a text, an address or a coordinate.

    /// <summary>A soft-deleted listing was deleted for good (id and a reason label).</summary>
    [LoggerMessage(EventId = 8840, Level = LogLevel.Information, Message = "Listing {ListingId} purged ({Reason}).")]
    public static partial void ListingPurged(ILogger logger, Guid listingId, DeletionReason reason);

    /// <summary>The purge of one listing failed; it stays in the queue (id and exception type only).</summary>
    [LoggerMessage(EventId = 8841, Level = LogLevel.Error, Message = "Purging listing {ListingId} failed ({ExceptionType}).")]
    public static partial void ListingPurgeFailed(ILogger logger, Guid listingId, string exceptionType);

    /// <summary>A retention warning e-mail was queued for an author (ids and a count only; the author's e-mail address and the listing titles are never logged).</summary>
    [LoggerMessage(EventId = 8842, Level = LogLevel.Information, Message = "Retention warning queued for author {AuthorId}: {Listings} listings.")]
    public static partial void RetentionWarningQueued(ILogger logger, Guid authorId, int listings);

    /// <summary>The warning e-mail was sent (or failed for good) and the deletion dates were stamped (ids and a count only).</summary>
    [LoggerMessage(EventId = 8843, Level = LogLevel.Information, Message = "Retention notice for author {AuthorId} recorded on {Listings} listings ({Result}).")]
    public static partial void RetentionNoticeRecorded(ILogger logger, Guid authorId, int listings, RetentionNoticeResult result);

    /// <summary>The retention rule soft-deleted a Closed listing (id and the path only).</summary>
    [LoggerMessage(EventId = 8844, Level = LogLevel.Information, Message = "Listing {ListingId} deleted by the retention rule ({Path}).")]
    public static partial void RetentionDeleted(ILogger logger, Guid listingId, RetentionDeletePath path);

    /// <summary>Closed listings without a date got one (a count only).</summary>
    [LoggerMessage(EventId = 8845, Level = LogLevel.Information, Message = "{Count} Closed listings got a retention date.")]
    public static partial void RetentionDatesInitialised(ILogger logger, int count);

    /// <summary>The retention delete of one listing failed; it is tried again by the next pass (id and exception type only).</summary>
    [LoggerMessage(EventId = 8851, Level = LogLevel.Error, Message = "Retention delete of listing {ListingId} failed ({ExceptionType}).")]
    public static partial void RetentionDeleteFailed(ILogger logger, Guid listingId, string exceptionType);

    /// <summary>A retention pass finished (counts and duration only).</summary>
    [LoggerMessage(EventId = 8850, Level = LogLevel.Information, Message = "Retention pass: {Dated} dated, {Warned} warned, {Deleted} deleted, {Failed} failed, {DurationMs} ms.")]
    public static partial void RetentionPassDone(ILogger logger, int dated, int warned, int deleted, int failed, long durationMs);

    /// <summary>A permanently failed warning e-mail: the listings in it are treated like those of an author who cannot be mailed (ids and a count only).</summary>
    [LoggerMessage(EventId = 8852, Level = LogLevel.Warning, Message = "The retention warning for author {AuthorId} could not be recorded as sent ({ExceptionType}); the e-mail row was removed.")]
    public static partial void RetentionNoticeNotRecorded(ILogger logger, Guid authorId, string exceptionType);

    /// <summary>A retention warning could not be built (a code only): its listings are stamped as warned so the pass does not queue it again every hour.</summary>
    [LoggerMessage(EventId = 8853, Level = LogLevel.Warning, Message = "The retention warning for author {AuthorId} could not be built ({Code}); its listings are stamped as warned.")]
    public static partial void RetentionWarningUnbuildable(ILogger logger, Guid authorId, string code);

    /// <summary>A purge pass finished (counts and duration only).</summary>
    [LoggerMessage(EventId = 8846, Level = LogLevel.Information, Message = "Purge pass: {Purged} purged, {Failed} failed, {DurationMs} ms.")]
    public static partial void PurgePassDone(ILogger logger, int purged, int failed, long durationMs);

    /// <summary>A pass stopped before the queue was empty because its time budget was used up.</summary>
    [LoggerMessage(EventId = 8847, Level = LogLevel.Warning, Message = "The purge pass reached its time budget of {BudgetSeconds} s; the rest waits for the next pass.")]
    public static partial void PurgePassCutOff(ILogger logger, double budgetSeconds);

    /// <summary>Report rows of listings that no longer exist were scrubbed on the way (the report/delete race backstop; a count only).</summary>
    [LoggerMessage(EventId = 8848, Level = LogLevel.Information, Message = "{Count} orphan reports scrubbed of their comments.")]
    public static partial void OrphanReportsScrubbed(ILogger logger, int count);

    /// <summary>Rows of the creation ledger older than the keep time were deleted (a count only).</summary>
    [LoggerMessage(EventId = 8849, Level = LogLevel.Information, Message = "{Count} creation ledger rows pruned.")]
    public static partial void CreationLedgerPruned(ILogger logger, int count);

    // Match confirmation (FEAT-029, EventIds 8854-8856). Ids and codes only: never an address or a listing title.

    /// <summary>The author of a listing confirmed a match and a request was sent (own listing, counterpart, request, kind, outcome).</summary>
    [LoggerMessage(EventId = 8854, Level = LogLevel.Information, Message = "Match of listing {ListingId} with {CounterpartListingId} confirmed: request {RequestId}, kind {Kind}, outcome {Outcome}.")]
    public static partial void MatchConfirmed(ILogger logger, Guid listingId, Guid counterpartListingId, Guid requestId, string kind, string outcome);

    /// <summary>A match confirmation was refused by a rule (the stable problem code).</summary>
    [LoggerMessage(EventId = 8855, Level = LogLevel.Information, Message = "Match confirmation by {UserId} refused ({Code}).")]
    public static partial void MatchConfirmRefused(ILogger logger, Guid userId, string code);

    /// <summary>A match was confirmed again while the request is still open or accepted: nothing was written.</summary>
    [LoggerMessage(EventId = 8856, Level = LogLevel.Debug, Message = "Match of listing {ListingId} with {CounterpartListingId} was confirmed already; nothing written.")]
    public static partial void MatchConfirmRepeat(ILogger logger, Guid listingId, Guid counterpartListingId);
}
