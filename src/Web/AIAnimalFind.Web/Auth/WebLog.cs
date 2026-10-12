namespace AIAnimalFind.Web.Auth;

/// <summary>
/// The Web log events (EventIds 7101-7401, design section 8). Source generated; the templates take no password, token, ID token,
/// verifier, request or response body, and an email only in its masked form (<see cref="EmailMask"/>).
/// </summary>
internal static partial class WebLog
{
    [LoggerMessage(EventId = 7201, Level = LogLevel.Debug, Message = "Session {SessionId} refreshed.")]
    public static partial void SessionRefreshed(ILogger logger, string sessionId);

    [LoggerMessage(EventId = 7202, Level = LogLevel.Information, Message = "Session {SessionId} ended: {Cause}.")]
    public static partial void SessionEnded(ILogger logger, string sessionId, string cause);

    [LoggerMessage(EventId = 7203, Level = LogLevel.Warning, Message = "Session {SessionId} refresh deferred: {Reason}.")]
    public static partial void SessionRefreshDeferred(ILogger logger, string sessionId, string reason);

    [LoggerMessage(EventId = 7401, Level = LogLevel.Warning, Message = "Auth call failed: operation {Operation}, status {StatusCode}, reason {Reason}, exception {ExceptionType}, Auth trace id {TraceId}.")]
    public static partial void AuthCallFailed(ILogger logger, string operation, int? statusCode, string reason, string? exceptionType, string? traceId);
}
