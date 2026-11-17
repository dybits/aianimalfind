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

    /// <summary>The chip lookup after a save failed (listing id and exception type only; the listing was saved and the answer is "no match").</summary>
    [LoggerMessage(EventId = 8772, Level = LogLevel.Warning, Message = "The chip lookup for listing {ListingId} failed ({ExceptionType}).")]
    public static partial void ChipLookupFailed(ILogger logger, Guid listingId, string exceptionType);

    /// <summary>A lost chip match refreshed its counterparts (ids and a count only).</summary>
    [LoggerMessage(EventId = 8773, Level = LogLevel.Debug, Message = "Listing {ListingId} lost a chip match; {Count} counterparts were refreshed.")]
    public static partial void ChipFanOutDone(ILogger logger, Guid listingId, int count);

    /// <summary>More counterparts than the cap exist; the rest refresh at their next change (the cap only).</summary>
    [LoggerMessage(EventId = 8774, Level = LogLevel.Warning, Message = "A lost chip match has more counterparts than the cap of {Cap}; the rest are not refreshed now.")]
    public static partial void ChipFanOutCapped(ILogger logger, int cap);

    /// <summary>A result document of the AI service could not be used (a cause code only: invalid-json, schema, listing-mismatch, too-large, timeout, storage).</summary>
    [LoggerMessage(EventId = 8781, Level = LogLevel.Warning, Message = "The result document of listing {ListingId} could not be used ({Cause}).")]
    public static partial void ResultDocumentInvalid(ILogger logger, Guid listingId, string cause);
}
