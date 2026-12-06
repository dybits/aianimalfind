using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Google;
using Auth.Infrastructure.Roles;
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

    /// <summary>Neutral id reported by 3901 if counting a no-op grant or revoke fails (a no-op has no audit event; 1501 and 1502 mean granted and revoked).</summary>
    internal const int RoleNoOpAuditId = 1500;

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

    /// <summary>1501: a role was granted. Written after the commit; a failing log sink never changes the outcome.</summary>
    public void RoleGranted(Guid actorId, Guid targetId, string? targetEmail, string role) =>
        Write(1501, () =>
        {
            _metrics.RoleChange("grant", "applied");
            if (_logger.IsEnabled(LogLevel.Information))
            {
                LogRoleGranted(_logger, actorId, targetId, EmailMasker.Mask(targetEmail), role, _clientIp.GetClientIp());
            }
        });

    /// <summary>1502: a role was revoked, the target's security stamp changed and <paramref name="sessionsRevoked"/> refresh sessions ended.</summary>
    public void RoleRevoked(Guid actorId, Guid targetId, string? targetEmail, string role, int sessionsRevoked) =>
        Write(1502, () =>
        {
            _metrics.RoleChange("revoke", "applied");
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                LogRoleRevoked(_logger, actorId, targetId, EmailMasker.Mask(targetEmail), role, sessionsRevoked, _clientIp.GetClientIp());
            }
        });

    /// <summary>A grant or revoke that changed nothing (the role was already in the wanted state): counted, not audited as granted or revoked.</summary>
    public void RoleChangeNoOp(RoleOperation operation) =>
        Write(
            RoleNoOpAuditId, // metric only: no audit entry of its own
 () => _metrics.RoleChange(MetricName(operation), "noop"));

    /// <summary>
    /// 1503: a role change was refused. The role name is written only when it is a real role: an invalid name is user input and is
    /// never logged (<paramref name="role"/> is ignored for <see cref="RoleRefusalReason.InvalidRole"/>).
    /// </summary>
    public void RoleChangeRefused(RoleOperation operation, RoleRefusalReason reason, Guid actorId, Guid? targetId, string? targetEmail, string? role, StaffEligibility? eligibility = null) =>
        Write(1503, () =>
        {
            _metrics.RoleChange(MetricName(operation), "refused");
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                LogRoleChangeRefused(
                    _logger,
                    operation,
                    reason,
                    reason == RoleRefusalReason.NotEligible && eligibility is { } state ? state.ToString() : "-",
                    actorId,
                    targetId,
                    EmailMasker.Mask(targetEmail),
                    reason == RoleRefusalReason.InvalidRole ? "-" : role ?? "-",
                    _clientIp.GetClientIp());
            }
        });

    /// <summary>
    /// 1504: a role management call was denied because the caller lacks Admin (self-escalation attempts included). The actor is the
    /// token's subject when it parses; the target is the id of the route.
    /// </summary>
    public void RoleManagementDenied(RoleOperation operation, Guid? actorId, Guid? targetId, string? role) =>
        Write(1504, () =>
        {
            _metrics.RoleChange(MetricName(operation), "denied");
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                LogRoleManagementDenied(_logger, operation, actorId, targetId, role ?? "-", _clientIp.GetClientIp());
            }
        });

    /// <summary>1505: the first-Admin bootstrap granted Admin to the configured owner on a Google sign-in.</summary>
    public void BootstrapApplied(Guid userId, string? email) =>
        Write(1505, () =>
        {
            _metrics.BootstrapAdmin("applied");
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                LogBootstrapApplied(_logger, userId, EmailMasker.Mask(email), _clientIp.GetClientIp());
            }
        });

    /// <summary>1506: the configured owner signed in but the bootstrap did not grant Admin (an Admin exists, or the lock timed out).</summary>
    public void BootstrapIgnored(Guid userId, string? email, BootstrapIgnoredReason reason) =>
        Write(1506, () =>
        {
            _metrics.BootstrapAdmin("ignored");
            if (_logger.IsEnabled(LogLevel.Information))
            {
                LogBootstrapIgnored(_logger, reason, userId, EmailMasker.Mask(email), _clientIp.GetClientIp());
            }
        });

    /// <summary>1507: an Admin looked users up. Only the kind of filter and the number of results are written, never the filter value or the results.</summary>
    public void UserLookup(Guid actorId, UserLookupFilter filter, int resultCount) =>
        Write(1507, () =>
        {
            if (_logger.IsEnabled(LogLevel.Information))
            {
                LogUserLookup(_logger, actorId, filter, resultCount, _clientIp.GetClientIp());
            }
        });

    /// <summary>2301: the bootstrap email is configured (operational, masked). Written once at start-up.</summary>
    public void BootstrapConfigured(string? email) =>
        Write(2301, () => LogBootstrapConfigured(_operationalLogger, EmailMasker.Mask(email)));

    /// <summary>3502: the role lock timed out (another role change held it for more than 5 seconds).</summary>
    public void RoleLockTimeout(RoleOperation operation) =>
        Write(3502, () => LogRoleLockTimeout(_operationalLogger, operation));

    /// <summary>
    /// 1601: an account was deleted by its owner (the point of no return). User id and counts only; never an email (FEAT-010).
    /// </summary>
    public void AccountDeleted(Guid userId, ReauthenticationMethod method, bool wasAdmin, DataErasureState dataErasure) =>
        Write(1601, () =>
        {
            _metrics.AccountDeleted(method);
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                LogAccountDeleted(_logger, userId, method, wasAdmin, dataErasure, _clientIp.GetClientIp());
            }
        });

    /// <summary>1602: an account deletion was refused (user id and the reason only; the password and the typed word are never logged).</summary>
    public void AccountDeletionRefused(Guid userId, DeletionRefusalReason reason) =>
        Write(1602, () =>
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                LogAccountDeletionRefused(_logger, userId, reason, _clientIp.GetClientIp());
            }
        });

    /// <summary>1603: Main confirmed that it erased its data of a deleted account.</summary>
    public void UserErasureConfirmedByMain(Guid userId, int attempts) =>
        Write(1603, () => LogUserErasureConfirmed(_operationalLogger, userId, attempts));

    /// <summary>3601: one call to Main failed; the retrier tries again after the given time.</summary>
    public void UserErasureDeliveryFailed(Guid userId, int attempt, DeliveryFailureKind kind, long nextAttemptInSeconds) =>
        Write(3601, () => LogUserErasureDeliveryFailed(_operationalLogger, userId, attempt, kind, nextAttemptInSeconds));

    /// <summary>
    /// 3602: erasures are still pending (count and age of the oldest only). The level is chosen by the caller: Warning after
    /// <c>Erasure:WarnAfter</c>, Error after <c>Erasure:ErrorAfter</c>.
    /// </summary>
    public void UserErasurePending(LogLevel level, int count, long oldestAgeHours) =>
        Write(3602, () => LogUserErasurePending(_operationalLogger, level, count, oldestAgeHours));

    /// <summary>Sets the value the pending-erasures gauge reports (set by the retrier after each pass).</summary>
    public void SetErasurePending(int count) => _metrics.SetErasurePending(count);

    /// <summary>
    /// 1701: the provider accepted the deletion confirmation e-mail (FEAT-012). Former user id, attempts and the minutes since the erasure
    /// completed only; never the address, subject or text.
    /// </summary>
    public void DeletionConfirmationSent(Guid userId, int attempts, long delayMinutes) =>
        Write(1701, () =>
        {
            _metrics.DeletionConfirmationSent();
            if (_operationalLogger.IsEnabled(LogLevel.Information))
            {
                LogDeletionConfirmationSent(_operationalLogger, userId, attempts, delayMinutes);
            }
        });

    /// <summary>
    /// 1702: the confirmation e-mail was given up and the address deleted without a mail (FEAT-012). The pseudonymous failure record
    /// (former user id, attempts, the provider code of the last failure, the reason); never the address.
    /// </summary>
    public void DeletionConfirmationGivenUp(Guid userId, int attempts, string? lastFailure, DeletionConfirmationGiveUpReason reason) =>
        Write(1702, () =>
        {
            _metrics.DeletionConfirmationGivenUp(reason);
            if (_operationalLogger.IsEnabled(LogLevel.Error))
            {
                LogDeletionConfirmationGivenUp(_operationalLogger, userId, attempts, lastFailure ?? "none", reason);
            }
        });

    /// <summary>1703: the provider rejected the address for good; the row was deleted and no further attempt is made (FEAT-012). Ids and the provider code only.</summary>
    public void DeletionConfirmationRejected(Guid userId, int attempts, string code) =>
        Write(1703, () =>
        {
            _metrics.DeletionConfirmationRejected();
            if (_operationalLogger.IsEnabled(LogLevel.Warning))
            {
                LogDeletionConfirmationRejected(_operationalLogger, userId, attempts, code);
            }
        });

    /// <summary>Counts one address captured in a deletion transaction (metric only; the id is not logged for a success).</summary>
    public void DeletionConfirmationCaptured() => _metrics.DeletionConfirmationCaptured();

    /// <summary>Counts one send that the provider answered with slow down (metric only; the log line is 3703).</summary>
    public void DeletionConfirmationThrottled() => _metrics.DeletionConfirmationThrottled();

    /// <summary>Sets what the confirmation gauges report (set by the dispatcher after each pass).</summary>
    public void SetDeletionConfirmationPending(int due, int waitingForErasure, long oldestDueAgeSeconds) =>
        _metrics.SetDeletionConfirmationPending(due, waitingForErasure, oldestDueAgeSeconds);

    /// <summary>
    /// 1801: a verification link was issued or refused for budget reasons (FEAT-013, ADR-0025). User id, origin and outcome code only; never the
    /// address, token, hash or link.
    /// </summary>
    public void EmailVerificationIssued(Guid userId, EmailVerificationOrigin origin, EmailVerificationIssueOutcome outcome) =>
        Write(1801, () =>
        {
            _metrics.EmailVerificationIssued(origin, outcome);
            if (_logger.IsEnabled(LogLevel.Information))
            {
                LogEmailVerificationIssued(_logger, userId, origin, outcome, _clientIp.GetClientIp());
            }
        });

    /// <summary>1802: an address was verified by its link (user id only).</summary>
    public void EmailVerified(Guid userId) =>
        Write(1802, () =>
        {
            _metrics.EmailVerificationConfirmed(EmailVerificationConfirmResult.Verified);
            if (_logger.IsEnabled(LogLevel.Information))
            {
                LogEmailVerified(_logger, userId, _clientIp.GetClientIp());
            }
        });

    /// <summary>
    /// 1803: a link was opened but changed nothing (expired, no longer valid, invalid, already verified). The reason code only; <paramref name="userId"/> is
    /// known for every reason except <see cref="EmailVerificationConfirmResult.Invalid"/>.
    /// </summary>
    public void EmailVerificationRejected(EmailVerificationConfirmResult reason, Guid? userId) =>
        Write(1803, () =>
        {
            _metrics.EmailVerificationConfirmed(reason);
            if (_logger.IsEnabled(LogLevel.Information))
            {
                LogEmailVerificationRejected(_logger, reason, userId, _clientIp.GetClientIp());
            }
        });

    /// <summary>1804: a resend was refused (cooldown, hourly or daily cap, budget reserve; user id and reason only).</summary>
    public void EmailVerificationResendRefused(Guid userId, EmailVerificationResendRefusal reason) =>
        Write(1804, () =>
        {
            _metrics.EmailVerificationResendRefused(reason);
            if (_logger.IsEnabled(LogLevel.Information))
            {
                LogEmailVerificationResendRefused(_logger, userId, reason, _clientIp.GetClientIp());
            }
        });

    private static string MetricName(RoleOperation operation) => operation switch
    {
        RoleOperation.Grant => "grant",
        RoleOperation.Revoke => "revoke",
        _ => "lookup",
    };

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

    [LoggerMessage(EventId = 1501, Level = LogLevel.Information, Message = "Role granted. ActorId={ActorId} TargetId={TargetId} MaskedEmail={MaskedEmail} Role={Role} ClientIp={ClientIp}")]
    private static partial void LogRoleGranted(ILogger logger, Guid actorId, Guid targetId, string maskedEmail, string role, string clientIp);

    [LoggerMessage(EventId = 1502, Level = LogLevel.Warning, Message = "Role revoked. ActorId={ActorId} TargetId={TargetId} MaskedEmail={MaskedEmail} Role={Role} SessionsRevoked={SessionsRevoked} ClientIp={ClientIp}")]
    private static partial void LogRoleRevoked(ILogger logger, Guid actorId, Guid targetId, string maskedEmail, string role, int sessionsRevoked, string clientIp);

    [LoggerMessage(EventId = 1503, Level = LogLevel.Warning, Message = "Role change refused. Operation={Operation} Reason={Reason} Eligibility={Eligibility} ActorId={ActorId} TargetId={TargetId} MaskedEmail={MaskedEmail} Role={Role} ClientIp={ClientIp}")]
    private static partial void LogRoleChangeRefused(ILogger logger, RoleOperation operation, RoleRefusalReason reason, string eligibility, Guid actorId, Guid? targetId, string maskedEmail, string role, string clientIp);

    [LoggerMessage(EventId = 1504, Level = LogLevel.Warning, Message = "Role management denied: the caller is not an Admin. Operation={Operation} ActorId={ActorId} TargetId={TargetId} Role={Role} ClientIp={ClientIp}")]
    private static partial void LogRoleManagementDenied(ILogger logger, RoleOperation operation, Guid? actorId, Guid? targetId, string role, string clientIp);

    [LoggerMessage(EventId = 1505, Level = LogLevel.Warning, Message = "Bootstrap admin applied. UserId={UserId} MaskedEmail={MaskedEmail} ClientIp={ClientIp}")]
    private static partial void LogBootstrapApplied(ILogger logger, Guid userId, string maskedEmail, string clientIp);

    [LoggerMessage(EventId = 1506, Level = LogLevel.Information, Message = "Bootstrap admin ignored. Reason={Reason} UserId={UserId} MaskedEmail={MaskedEmail} ClientIp={ClientIp}")]
    private static partial void LogBootstrapIgnored(ILogger logger, BootstrapIgnoredReason reason, Guid userId, string maskedEmail, string clientIp);

    [LoggerMessage(EventId = 1507, Level = LogLevel.Information, Message = "Admin user lookup. ActorId={ActorId} FilterKind={FilterKind} ResultCount={ResultCount} ClientIp={ClientIp}")]
    private static partial void LogUserLookup(ILogger logger, Guid actorId, UserLookupFilter filterKind, int resultCount, string clientIp);

    [LoggerMessage(EventId = 1601, Level = LogLevel.Warning, Message = "Account deleted by its owner. UserId={UserId} Method={Method} WasAdmin={WasAdmin} DataErasure={DataErasure} ClientIp={ClientIp}")]
    private static partial void LogAccountDeleted(ILogger logger, Guid userId, ReauthenticationMethod method, bool wasAdmin, DataErasureState dataErasure, string clientIp);

    [LoggerMessage(EventId = 1602, Level = LogLevel.Warning, Message = "Account deletion refused. UserId={UserId} Reason={Reason} ClientIp={ClientIp}")]
    private static partial void LogAccountDeletionRefused(ILogger logger, Guid userId, DeletionRefusalReason reason, string clientIp);

    [LoggerMessage(EventId = 1603, Level = LogLevel.Information, Message = "Main confirmed the erasure of a deleted account. UserId={UserId} Attempts={Attempts}")]
    private static partial void LogUserErasureConfirmed(ILogger logger, Guid userId, int attempts);

    [LoggerMessage(EventId = 1701, Level = LogLevel.Information, Message = "Deletion confirmation e-mail accepted by the provider. UserId={UserId} Attempts={Attempts} DelayMinutes={DelayMinutes}")]
    private static partial void LogDeletionConfirmationSent(ILogger logger, Guid userId, int attempts, long delayMinutes);

    [LoggerMessage(EventId = 1702, Level = LogLevel.Error, Message = "Deletion confirmation e-mail given up; the address was deleted without a mail. UserId={UserId} Attempts={Attempts} LastFailure={LastFailure} Reason={Reason}")]
    private static partial void LogDeletionConfirmationGivenUp(ILogger logger, Guid userId, int attempts, string lastFailure, DeletionConfirmationGiveUpReason reason);

    [LoggerMessage(EventId = 1703, Level = LogLevel.Warning, Message = "Deletion confirmation e-mail rejected by the provider for good; the address was deleted. UserId={UserId} Attempts={Attempts} Code={Code}")]
    private static partial void LogDeletionConfirmationRejected(ILogger logger, Guid userId, int attempts, string code);

    [LoggerMessage(EventId = 1801, Level = LogLevel.Information, Message = "Verification link issued. UserId={UserId} Origin={Origin} Outcome={Outcome} ClientIp={ClientIp}")]
    private static partial void LogEmailVerificationIssued(ILogger logger, Guid userId, EmailVerificationOrigin origin, EmailVerificationIssueOutcome outcome, string clientIp);

    [LoggerMessage(EventId = 1802, Level = LogLevel.Information, Message = "E-mail address verified. UserId={UserId} ClientIp={ClientIp}")]
    private static partial void LogEmailVerified(ILogger logger, Guid userId, string clientIp);

    [LoggerMessage(EventId = 1803, Level = LogLevel.Information, Message = "Verification link rejected. Reason={Reason} UserId={UserId} ClientIp={ClientIp}")]
    private static partial void LogEmailVerificationRejected(ILogger logger, EmailVerificationConfirmResult reason, Guid? userId, string clientIp);

    [LoggerMessage(EventId = 1804, Level = LogLevel.Information, Message = "Verification resend refused. UserId={UserId} Reason={Reason} ClientIp={ClientIp}")]
    private static partial void LogEmailVerificationResendRefused(ILogger logger, Guid userId, EmailVerificationResendRefusal reason, string clientIp);

    [LoggerMessage(EventId = 3601, Level = LogLevel.Warning, Message = "The erasure call to Main failed. UserId={UserId} Attempt={Attempt} FailureKind={FailureKind} NextAttemptInSeconds={NextAttemptInSeconds}")]
    private static partial void LogUserErasureDeliveryFailed(ILogger logger, Guid userId, int attempt, DeliveryFailureKind failureKind, long nextAttemptInSeconds);

    [LoggerMessage(EventId = 3602, Message = "{Count} account erasures are still pending in Main; the oldest was requested {OldestAgeHours} hours ago.")]
    private static partial void LogUserErasurePending(ILogger logger, LogLevel level, int count, long oldestAgeHours);

    [LoggerMessage(EventId = 2301, Level = LogLevel.Information, Message = "Bootstrap admin email configured: {MaskedEmail}")]
    private static partial void LogBootstrapConfigured(ILogger logger, string maskedEmail);

    [LoggerMessage(EventId = 3502, Level = LogLevel.Warning, Message = "The role lock timed out: another role change was in progress. Operation={Operation}")]
    private static partial void LogRoleLockTimeout(ILogger logger, RoleOperation operation);

    [LoggerMessage(EventId = 3901, Level = LogLevel.Error, Message = "An audit entry could not be written; the request outcome was not changed. AuditEventId={AuditEventId} ExceptionType={ExceptionType}")]
    private static partial void LogAuditWriteFailed(ILogger logger, int auditEventId, string exceptionType);
}
#pragma warning restore CA1873
