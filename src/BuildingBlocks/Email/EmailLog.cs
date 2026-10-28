using Microsoft.Extensions.Logging;

namespace AIAnimalFind.Email;

/// <summary>
/// The log events of the e-mail building block (EventIds 9001 to 9010, shared by every service that sends e-mail). The templates take
/// the message id, status codes and exception types only: never an address, a subject, a body, a path or a provider message.
/// </summary>
internal static partial class EmailLog
{
    /// <summary>A message was written to the pickup folder.</summary>
    [LoggerMessage(EventId = 9001, Level = LogLevel.Information, Message = "E-mail {MessageId} written to the pickup folder.")]
    public static partial void PickupWritten(ILogger logger, Guid messageId);

    /// <summary>A message could not be written to the pickup folder (exception type only: its message can contain a path with a user name).</summary>
    [LoggerMessage(EventId = 9002, Level = LogLevel.Warning, Message = "E-mail {MessageId} could not be written to the pickup folder ({ExceptionType}).")]
    public static partial void PickupFailed(ILogger logger, Guid messageId, string exceptionType);

    /// <summary>ACS accepted a message.</summary>
    [LoggerMessage(EventId = 9003, Level = LogLevel.Information, Message = "E-mail {MessageId} accepted by the provider.")]
    public static partial void AcsAccepted(ILogger logger, Guid messageId);

    /// <summary>ACS answered with a throttling status.</summary>
    [LoggerMessage(EventId = 9004, Level = LogLevel.Warning, Message = "E-mail {MessageId} was throttled by the provider; retry after {RetryAfterSeconds} s.")]
    public static partial void AcsThrottled(ILogger logger, Guid messageId, int retryAfterSeconds);

    /// <summary>ACS failed (HTTP status and provider error code only).</summary>
    [LoggerMessage(EventId = 9005, Level = LogLevel.Warning, Message = "E-mail {MessageId} was not sent: status {Status}, code {Code}, permanent {Permanent}.")]
    public static partial void AcsFailed(ILogger logger, Guid messageId, int status, string code, bool permanent);

    /// <summary>The call to ACS failed without an HTTP answer (exception type only).</summary>
    [LoggerMessage(EventId = 9006, Level = LogLevel.Warning, Message = "E-mail {MessageId} was not sent: the provider could not be reached ({ExceptionType}).")]
    public static partial void AcsUnreachable(ILogger logger, Guid messageId, string exceptionType);
}
