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

    private readonly ILogger _logger;
    private readonly IClientIpAccessor _clientIp;
    private readonly AuthMetrics _metrics;

    public AuthAudit(ILoggerFactory loggerFactory, IClientIpAccessor clientIp, AuthMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);

        _logger = loggerFactory.CreateLogger(Category);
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
}
#pragma warning restore CA1873
