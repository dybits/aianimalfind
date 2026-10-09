using Auth.Infrastructure.Google;
using Microsoft.Extensions.Logging;

namespace Auth.Infrastructure.Audit;

/// <summary>Why a login attempt failed. Written to the audit log only; the response never tells.</summary>
public enum LoginFailureReason
{
    /// <summary>No account exists for the email.</summary>
    UnknownEmail,

    /// <summary>The account is locked out.</summary>
    LockedOut,

    /// <summary>The password is wrong.</summary>
    WrongPassword,

    /// <summary>The account has no password (created by Google sign-in, or its password was removed by the Google link).</summary>
    NoPassword,
}

/// <summary>
/// Structured audit events (BR-11), category <c>AIAnimalFind.Auth.Audit</c>, fixed EventIds. Every entry has the user
/// id (if known), the masked email (if known) and the client IP; never a password, token, hash or key.
/// </summary>
#pragma warning disable CA1873 // Every call is guarded by IsEnabled; the analyzer does not recognise the guard for source-generated log methods.
public sealed partial class AuthAudit
{
    /// <summary>The logger category of every audit event.</summary>
    public const string Category = "AIAnimalFind.Auth.Audit";

    /// <summary>
    /// The event id reported by 3901 when counting a 503 fails: the operational event 3401 that explains the 503 (the 503 itself
    /// has no audit entry, only a metric).
    /// </summary>
    internal const int GoogleUnavailableAuditId = 3401;

    private readonly ILogger _logger;
    private readonly ILogger _operationalLogger;
    private readonly IClientIpAccessor _clientIp;
    private readonly AuthMetrics _metrics;

    public AuthAudit(ILoggerFactory loggerFactory, IClientIpAccessor clientIp, AuthMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);

        _logger = loggerFactory.CreateLogger(Category);
        _operationalLogger = loggerFactory.CreateLogger(typeof(AuthAudit).FullName!);
        _clientIp = clientIp;
        _metrics = metrics;
    }

    public void UserRegistered(Guid userId, string? email)
    {
        _metrics.Registered();
        if (_logger.IsEnabled(LogLevel.Information))
        {
            LogUserRegistered(_logger, userId, EmailMasker.Mask(email), _clientIp.GetClientIp());
        }
    }

    public void RegistrationRejectedDuplicate(string? email)
    {
        if (_logger.IsEnabled(LogLevel.Information))
        {
            LogRegistrationRejected(_logger, EmailMasker.Mask(email), _clientIp.GetClientIp());
        }
    }

    public void LoginSucceeded(Guid userId, string? email, Guid sessionId)
    {
        _metrics.Login(succeeded: true);
        if (_logger.IsEnabled(LogLevel.Information))
        {
            LogLoginSucceeded(_logger, userId, EmailMasker.Mask(email), sessionId, _clientIp.GetClientIp());
        }
    }

    public void LoginFailed(Guid? userId, string? email, LoginFailureReason reason)
    {
        _metrics.Login(succeeded: false);
        if (_logger.IsEnabled(LogLevel.Warning))
        {
            LogLoginFailed(_logger, userId, EmailMasker.Mask(email), reason, _clientIp.GetClientIp());
        }
    }

    public void AccountLockedOut(Guid userId, string? email)
    {
        _metrics.LockedOut();
        if (_logger.IsEnabled(LogLevel.Warning))
        {
            LogAccountLockedOut(_logger, userId, EmailMasker.Mask(email), _clientIp.GetClientIp());
        }
    }

    public void RefreshSucceeded(Guid userId, Guid sessionId)
    {
        _metrics.Refresh(succeeded: true);
        if (_logger.IsEnabled(LogLevel.Information))
        {
            LogRefreshSucceeded(_logger, userId, sessionId, _clientIp.GetClientIp());
        }
    }

    public void RefreshRejected(string reason)
    {
        _metrics.Refresh(succeeded: false);
        if (_logger.IsEnabled(LogLevel.Information))
        {
            LogRefreshRejected(_logger, reason, _clientIp.GetClientIp());
        }
    }

    /// <summary>Counts a login that was slower than the minimum response time.</summary>
    public void CountLoginFloorExceeded() => _metrics.LoginFloorExceeded();

    /// <summary>Counts a rejected refresh without a log entry, for rejections that another event already records.</summary>
    public void CountRefreshRejection() => _metrics.Refresh(succeeded: false);

    public void RefreshReuseDetected(Guid userId, Guid sessionId)
    {
        _metrics.RefreshReuse();
        if (_logger.IsEnabled(LogLevel.Warning))
        {
            LogRefreshReuseDetected(_logger, userId, sessionId, _clientIp.GetClientIp());
        }
    }

    public void Logout(Guid userId, Guid sessionId)
    {
        if (_logger.IsEnabled(LogLevel.Information))
        {
            LogLogout(_logger, userId, sessionId, _clientIp.GetClientIp());
        }
    }

    /// <summary>
    /// 1401: a Google sign-in for an existing account (found by the Google account id). <paramref name="emailMatches"/> is
    /// false when Google now reports another email than the one stored; the stored email is never changed silently.
    /// </summary>
    public void GoogleSignedIn(Guid userId, string? email, bool emailMatches, Guid sessionId) =>
        Write(1401, () =>
        {
            _metrics.GoogleSignInSucceeded("existing");
            if (_logger.IsEnabled(LogLevel.Information))
            {
                LogGoogleSignedIn(_logger, userId, EmailMasker.Mask(email), emailMatches, sessionId, _clientIp.GetClientIp());
            }
        });

    /// <summary>1402: first-time registration through Google (new account, role User, no password).</summary>
    public void GoogleRegistered(Guid userId, string? email, Guid sessionId) =>
        Write(1402, () =>
        {
            _metrics.GoogleSignInSucceeded("new");
            if (_logger.IsEnabled(LogLevel.Information))
            {
                LogGoogleRegistered(_logger, userId, EmailMasker.Mask(email), sessionId, _clientIp.GetClientIp());
            }
        });

    /// <summary>1403: a Google identity was linked to an existing password account (D2): password removed, sessions revoked.</summary>
    public void GoogleLinked(Guid userId, string? email, bool passwordRemoved, int sessionsRevoked, Guid sessionId) =>
        Write(1403, () =>
        {
            _metrics.GoogleSignInSucceeded("linked");
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                LogGoogleLinked(_logger, userId, EmailMasker.Mask(email), passwordRemoved, sessionsRevoked, sessionId, _clientIp.GetClientIp());
            }
        });

    /// <summary>
    /// 1404: a Google sign-in was refused. Only the reason category is written, never the token, the verifier or the claims.
    /// The user id and the email are known only when the proof itself was genuine (unverified email, conflicts).
    /// </summary>
    public void GoogleRejected(GoogleRejectionReason reason, Guid? userId = null, string? email = null) =>
        Write(1404, () =>
        {
            _metrics.GoogleSignInRejected();
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                LogGoogleRejected(_logger, reason, userId, EmailMasker.Mask(email), _clientIp.GetClientIp());
            }
        });

    /// <summary>Counts a Google sign-in that answered 503 (the operational log 3401 is written by the key validation).</summary>
    public void GoogleUnavailable() => Write(GoogleUnavailableAuditId, _metrics.GoogleSignInUnavailable);

    /// <summary>
    /// Runs one audit write so that a failing log sink can never change the outcome of the request: the failure is counted
    /// and reported as an operational error (3901, event id and exception type only, no payload), then swallowed.
    /// </summary>
#pragma warning disable CA1031 // By design: nothing a logger throws may reach the caller of an audit method.
    private void Write(int auditEventId, Action write)
    {
        try
        {
            write();
        }
        catch (Exception exception)
        {
            try
            {
                _metrics.AuditFailed();
                LogAuditWriteFailed(_operationalLogger, auditEventId, exception.GetType().Name);
            }
            catch (Exception)
            {
                // The operational log is broken as well; the request must still go on.
            }
        }
    }
#pragma warning restore CA1031

    [LoggerMessage(EventId = 1001, Level = LogLevel.Information, Message = "User registered. UserId={UserId} MaskedEmail={MaskedEmail} ClientIp={ClientIp}")]
    private static partial void LogUserRegistered(ILogger logger, Guid userId, string maskedEmail, string clientIp);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Information, Message = "Registration rejected: email already registered. MaskedEmail={MaskedEmail} ClientIp={ClientIp}")]
    private static partial void LogRegistrationRejected(ILogger logger, string maskedEmail, string clientIp);

    [LoggerMessage(EventId = 1101, Level = LogLevel.Information, Message = "Login succeeded. UserId={UserId} MaskedEmail={MaskedEmail} SessionId={SessionId} ClientIp={ClientIp}")]
    private static partial void LogLoginSucceeded(ILogger logger, Guid userId, string maskedEmail, Guid sessionId, string clientIp);

    [LoggerMessage(EventId = 1102, Level = LogLevel.Warning, Message = "Login failed. Reason={Reason} UserId={UserId} MaskedEmail={MaskedEmail} ClientIp={ClientIp}")]
    private static partial void LogLoginFailed(ILogger logger, Guid? userId, string maskedEmail, LoginFailureReason reason, string clientIp);

    [LoggerMessage(EventId = 1103, Level = LogLevel.Warning, Message = "Account locked out after repeated failed logins. UserId={UserId} MaskedEmail={MaskedEmail} ClientIp={ClientIp}")]
    private static partial void LogAccountLockedOut(ILogger logger, Guid userId, string maskedEmail, string clientIp);

    [LoggerMessage(EventId = 1201, Level = LogLevel.Information, Message = "Refresh succeeded. UserId={UserId} SessionId={SessionId} ClientIp={ClientIp}")]
    private static partial void LogRefreshSucceeded(ILogger logger, Guid userId, Guid sessionId, string clientIp);

    [LoggerMessage(EventId = 1202, Level = LogLevel.Information, Message = "Refresh rejected. Reason={Reason} ClientIp={ClientIp}")]
    private static partial void LogRefreshRejected(ILogger logger, string reason, string clientIp);

    [LoggerMessage(EventId = 1203, Level = LogLevel.Warning, Message = "Refresh token reuse detected; the session was revoked. UserId={UserId} SessionId={SessionId} ClientIp={ClientIp}")]
    private static partial void LogRefreshReuseDetected(ILogger logger, Guid userId, Guid sessionId, string clientIp);

    [LoggerMessage(EventId = 1301, Level = LogLevel.Information, Message = "Logout. UserId={UserId} SessionId={SessionId} ClientIp={ClientIp}")]
    private static partial void LogLogout(ILogger logger, Guid userId, Guid sessionId, string clientIp);

    [LoggerMessage(EventId = 1401, Level = LogLevel.Information, Message = "Google sign-in succeeded. UserId={UserId} MaskedEmail={MaskedEmail} EmailMatches={EmailMatches} SessionId={SessionId} ClientIp={ClientIp}")]
    private static partial void LogGoogleSignedIn(ILogger logger, Guid userId, string maskedEmail, bool emailMatches, Guid sessionId, string clientIp);

    [LoggerMessage(EventId = 1402, Level = LogLevel.Information, Message = "First-time registration through Google. UserId={UserId} MaskedEmail={MaskedEmail} SessionId={SessionId} ClientIp={ClientIp}")]
    private static partial void LogGoogleRegistered(ILogger logger, Guid userId, string maskedEmail, Guid sessionId, string clientIp);

    [LoggerMessage(EventId = 1403, Level = LogLevel.Warning, Message = "Google identity linked to a password account. UserId={UserId} MaskedEmail={MaskedEmail} PasswordRemoved={PasswordRemoved} SessionsRevoked={SessionsRevoked} SessionId={SessionId} ClientIp={ClientIp}")]
    private static partial void LogGoogleLinked(ILogger logger, Guid userId, string maskedEmail, bool passwordRemoved, int sessionsRevoked, Guid sessionId, string clientIp);

    [LoggerMessage(EventId = 1404, Level = LogLevel.Warning, Message = "Google sign-in rejected. Reason={Reason} UserId={UserId} MaskedEmail={MaskedEmail} ClientIp={ClientIp}")]
    private static partial void LogGoogleRejected(ILogger logger, GoogleRejectionReason reason, Guid? userId, string maskedEmail, string clientIp);

    [LoggerMessage(EventId = 3901, Level = LogLevel.Error, Message = "An audit entry could not be written; the request outcome was not changed. AuditEventId={AuditEventId} ExceptionType={ExceptionType}")]
    private static partial void LogAuditWriteFailed(ILogger logger, int auditEventId, string exceptionType);
}
#pragma warning restore CA1873
