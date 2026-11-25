namespace AIAnimalFind.Web.Auth;

/// <summary>
/// The Web log events (EventIds 7101-7401, design section 8). Source generated; the templates take no password, token, ID token,
/// verifier, request or response body, and an email only in its masked form (<see cref="EmailMask"/>).
/// </summary>
internal static partial class WebLog
{
    public static void SignInSucceeded(ILogger logger, SignInMethod method, string sessionId, string? email)
    {
        var methodName = MethodName(method);
        var masked = EmailMask.Mask(email);
        SignInSucceededCore(logger, methodName, sessionId, masked);
    }

    public static void SignInFailed(ILogger logger, SignInMethod method, AuthFailureKind kind, string? traceId, string? email)
    {
        var methodName = MethodName(method);
        var category = CategoryName(kind);
        var masked = EmailMask.Mask(email);
        SignInFailedCore(logger, methodName, category, traceId, masked);
    }

    public static void AccountRegistered(ILogger logger, string? email)
    {
        var masked = EmailMask.Mask(email);
        AccountRegisteredCore(logger, masked);
    }

    public static void SessionRefreshed(ILogger logger, string sessionId) => SessionRefreshedCore(logger, sessionId);

    public static void SessionEnded(ILogger logger, string sessionId, string cause) => SessionEndedCore(logger, sessionId, cause);

    public static void SessionRefreshDeferred(ILogger logger, string sessionId, string reason) => SessionRefreshDeferredCore(logger, sessionId, reason);

    public static void AuthCallFailed(ILogger logger, string operation, int? statusCode, string reason, string? exceptionType, string? traceId, long? elapsedMs = null) =>
        AuthCallFailedCore(logger, operation, statusCode, reason, exceptionType, traceId, elapsedMs);

    public static void MainCallFailed(ILogger logger, string operation, int? statusCode, string reason, string? exceptionType, string? traceId, long? elapsedMs = null) =>
        MainCallFailedCore(logger, operation, statusCode, reason, exceptionType, traceId, elapsedMs);

    public static void PhotoProxyRefused(ILogger logger, string reason, int? statusCode) => PhotoProxyRefusedCore(logger, reason, statusCode);

    [LoggerMessage(EventId = 7402, Level = LogLevel.Warning, Message = "Main call failed: operation {Operation}, status {StatusCode}, reason {Reason}, exception {ExceptionType}, Main trace id {TraceId}, elapsed {ElapsedMs} ms.")]
    private static partial void MainCallFailedCore(ILogger logger, string operation, int? statusCode, string reason, string? exceptionType, string? traceId, long? elapsedMs);

    [LoggerMessage(EventId = 7403, Level = LogLevel.Warning, Message = "The photo proxy refused a Main answer: reason {Reason}, status {StatusCode}.")]
    private static partial void PhotoProxyRefusedCore(ILogger logger, string reason, int? statusCode);

    private static string MethodName(SignInMethod method) => method switch
    {
        SignInMethod.Password => "password",
        SignInMethod.Register => "register",
        _ => "google",
    };

    private static string CategoryName(AuthFailureKind kind) => kind switch
    {
        AuthFailureKind.Validation => "validation",
        AuthFailureKind.InvalidCredentials => "invalid-credentials",
        AuthFailureKind.Conflict => "conflict",
        AuthFailureKind.Throttled => "throttled",
        AuthFailureKind.GoogleRejected => "google-rejected",
        AuthFailureKind.GoogleUnverified => "google-unverified",
        AuthFailureKind.GoogleDisabled => "google-disabled",
        _ => "unavailable",
    };

    [LoggerMessage(EventId = 7101, Level = LogLevel.Information, Message = "Sign-in succeeded: method {Method}, session {SessionId}, user {Email}.")]
    private static partial void SignInSucceededCore(ILogger logger, string method, string sessionId, string email);

    [LoggerMessage(EventId = 7102, Level = LogLevel.Information, Message = "Sign-in failed: method {Method}, category {Category}, Auth trace id {TraceId}, user {Email}.")]
    private static partial void SignInFailedCore(ILogger logger, string method, string category, string? traceId, string email);

    [LoggerMessage(EventId = 7103, Level = LogLevel.Information, Message = "Account registered: user {Email}.")]
    private static partial void AccountRegisteredCore(ILogger logger, string email);

    [LoggerMessage(EventId = 7201, Level = LogLevel.Debug, Message = "Session {SessionId} refreshed.")]
    private static partial void SessionRefreshedCore(ILogger logger, string sessionId);

    [LoggerMessage(EventId = 7202, Level = LogLevel.Information, Message = "Session {SessionId} ended: {Cause}.")]
    private static partial void SessionEndedCore(ILogger logger, string sessionId, string cause);

    [LoggerMessage(EventId = 7203, Level = LogLevel.Warning, Message = "Session {SessionId} refresh deferred: {Reason}.")]
    private static partial void SessionRefreshDeferredCore(ILogger logger, string sessionId, string reason);

    [LoggerMessage(EventId = 7501, Level = LogLevel.Warning, Message = "The error page was shown for request {RequestId}.")]
    public static partial void UnexpectedErrorShown(ILogger logger, string requestId);

    public static void SignedOut(ILogger logger, string sessionId, bool serverConfirmed) => SignedOutCore(logger, sessionId, serverConfirmed);

    [LoggerMessage(EventId = 7301, Level = LogLevel.Information, Message = "Session {SessionId} signed out, server confirmed {ServerConfirmed}.")]
    private static partial void SignedOutCore(ILogger logger, string sessionId, bool serverConfirmed);

    [LoggerMessage(EventId = 7401, Level = LogLevel.Warning, Message = "Auth call failed: operation {Operation}, status {StatusCode}, reason {Reason}, exception {ExceptionType}, Auth trace id {TraceId}, elapsed {ElapsedMs} ms.")]
    private static partial void AuthCallFailedCore(ILogger logger, string operation, int? statusCode, string reason, string? exceptionType, string? traceId, long? elapsedMs);
}
