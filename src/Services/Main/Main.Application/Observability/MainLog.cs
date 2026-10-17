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
}
