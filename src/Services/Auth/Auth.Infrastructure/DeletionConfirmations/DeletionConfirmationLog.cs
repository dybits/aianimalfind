using Microsoft.Extensions.Logging;

namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>
/// Operational log lines of the deletion confirmation e-mail (FEAT-012, ids 3701 to 3706). Structured templates only. A parameter is never an
/// address, a subject, a body or an <c>EmailMessage</c>; the only identifiers are the former user id (the erasure id), counts, ages and
/// provider failure codes.
/// </summary>
internal static partial class DeletionConfirmationLog
{
    [LoggerMessage(EventId = 3701, Level = LogLevel.Debug, Message = "No deletion confirmation stored: the account had no confirmed e-mail address. UserId={UserId}")]
    public static partial void CaptureSkipped(ILogger logger, Guid userId);

    [LoggerMessage(EventId = 3702, Level = LogLevel.Warning, Message = "A deletion confirmation e-mail failed temporarily. UserId={UserId} Attempt={Attempt} Code={Code} NextAttemptInSeconds={NextAttemptInSeconds}")]
    public static partial void SendFailedTransiently(ILogger logger, Guid userId, int attempt, string code, long nextAttemptInSeconds);

    [LoggerMessage(EventId = 3703, Level = LogLevel.Information, Message = "The mail provider asked to slow down; deletion confirmations wait. UserId={UserId} RetryAfterSeconds={RetryAfterSeconds}")]
    public static partial void Throttled(ILogger logger, Guid userId, long retryAfterSeconds);

    [LoggerMessage(EventId = 3704, Message = "Deletion confirmations: {PendingDue} due, {WaitingForErasure} waiting for the erasure; the oldest due one has waited {OldestDueAgeMinutes} minutes.")]
    public static partial void PassSummary(ILogger logger, LogLevel level, int pendingDue, int waitingForErasure, long oldestDueAgeMinutes);

    [LoggerMessage(EventId = 3705, Level = LogLevel.Warning, Message = "The deletion confirmation dispatcher could not read or write the database; it tries again after the first backoff step. ExceptionType={ExceptionType}")]
    public static partial void DataAccessFailed(ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 3706, Level = LogLevel.Information, Message = "Deletion confirmation e-mails are disabled by configuration; no address is stored for new deletions.")]
    public static partial void CaptureDisabled(ILogger logger);
}
