using Microsoft.Extensions.Logging;

namespace Auth.Infrastructure.EmailVerification;

/// <summary>
/// Operational log lines of e-mail verification (FEAT-013, ids 3801 to 3812). Structured templates only. A parameter is never an address, a
/// token, a hash, a link, an <c>EmailMessage</c> or a sender exception; the only identifiers are the user id and fixed codes.
/// </summary>
internal static partial class EmailVerificationLog
{
    [LoggerMessage(EventId = 3801, Level = LogLevel.Information, Message = "Verification link issued. UserId={UserId} Origin={Origin} Outcome={Outcome}")]
    public static partial void Issued(ILogger logger, Guid userId, EmailVerificationOrigin origin, EmailVerificationIssueOutcome outcome);

    [LoggerMessage(EventId = 3802, Level = LogLevel.Information, Message = "No verification link issued: the shared send budget is used up. UserId={UserId} Origin={Origin}")]
    public static partial void BudgetExhausted(ILogger logger, Guid userId, EmailVerificationOrigin origin);

    [LoggerMessage(EventId = 3803, Level = LogLevel.Information, Message = "The mail provider asked to slow down; verification mail waits. UserId={UserId} RetryAfterSeconds={RetryAfterSeconds}")]
    public static partial void ProviderThrottled(ILogger logger, Guid userId, long retryAfterSeconds);

    [LoggerMessage(EventId = 3804, Level = LogLevel.Warning, Message = "The verification mail could not be sent. UserId={UserId} Code={Code}")]
    public static partial void ProviderFailed(ILogger logger, Guid userId, string code);

    [LoggerMessage(EventId = 3805, Level = LogLevel.Warning, Message = "The mail provider did not answer within the send timeout; the link stays valid. UserId={UserId}")]
    public static partial void SendTimedOut(ILogger logger, Guid userId);

    [LoggerMessage(EventId = 3806, Level = LogLevel.Information, Message = "E-mail address verified. UserId={UserId}")]
    public static partial void Confirmed(ILogger logger, Guid userId);

    [LoggerMessage(EventId = 3807, Level = LogLevel.Debug, Message = "A verification link was opened for an already verified account. UserId={UserId}")]
    public static partial void AlreadyVerified(ILogger logger, Guid userId);

    [LoggerMessage(EventId = 3808, Level = LogLevel.Information, Message = "A verification link was rejected. Reason={Reason}")]
    public static partial void Rejected(ILogger logger, EmailVerificationConfirmResult reason);

    [LoggerMessage(EventId = 3809, Level = LogLevel.Information, Message = "A verification resend was refused. UserId={UserId} Reason={Reason}")]
    public static partial void ResendRefused(ILogger logger, Guid userId, EmailVerificationResendRefusal reason);

    [LoggerMessage(EventId = 3810, Level = LogLevel.Error, Message = "The verification token store failed. Operation={Operation} ExceptionType={ExceptionType}")]
    public static partial void StoreFailed(ILogger logger, string operation, string exceptionType);

    [LoggerMessage(EventId = 3811, Level = LogLevel.Debug, Message = "A verification confirm lost a concurrent update and is tried once more.")]
    public static partial void ConcurrencyRetry(ILogger logger);

    [LoggerMessage(EventId = 3812, Level = LogLevel.Warning, Message = "The verification mail path failed unexpectedly; the registration is not affected. UserId={UserId} ExceptionType={ExceptionType}")]
    public static partial void MailPathFailed(ILogger logger, Guid userId, string exceptionType);
}
