namespace AIAnimalFind.Web.Auth;

/// <summary>
/// The Web log events (EventIds 7101-7401, design section 8). Source generated; the templates take no password, token, ID token,
/// verifier, request or response body, and an email only in its masked form (<see cref="EmailMask"/>).
/// </summary>
internal static partial class WebLog
{
    [LoggerMessage(EventId = 7401, Level = LogLevel.Warning, Message = "Auth call failed: operation {Operation}, status {StatusCode}, reason {Reason}, exception {ExceptionType}, Auth trace id {TraceId}.")]
    public static partial void AuthCallFailed(ILogger logger, string operation, int? statusCode, string reason, string? exceptionType, string? traceId);
}
