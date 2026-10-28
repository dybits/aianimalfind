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

    /// <summary>An e-mail was dropped without sending because it can no longer be sent (a reason code: author-erased, counterpart-erased, request-missing, unsupported-kind).</summary>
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
}
