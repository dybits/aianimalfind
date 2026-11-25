using Microsoft.Extensions.Logging;

namespace Auth.Infrastructure.Email;

/// <summary>Operational log lines of the persisted send budget (FEAT-018, ids 4001 and 4002). No address, no timestamp list, no exception text.</summary>
internal static partial class AuthSendBudgetLog
{
    [LoggerMessage(EventId = 4001, Level = LogLevel.Warning, Message = "The e-mail send budget could not be restored from the database; no mail is sent until it is. ExceptionType={ExceptionType}")]
    public static partial void RestoreFailed(ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 4002, Level = LogLevel.Information, Message = "The e-mail send budget was restored. SendsInLastHour={SendsInLastHour} DeletionConfirmationWaiting={DeletionConfirmationWaiting}")]
    public static partial void Restored(ILogger logger, int sendsInLastHour, bool deletionConfirmationWaiting);
}
