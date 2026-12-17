using Microsoft.Extensions.Logging;

namespace Auth.Infrastructure.UnverifiedRemoval;

/// <summary>
/// Operational log lines of the automatic removal of never-verified accounts (FEAT-040, ids 3911 to 3917). Structured templates only. A parameter is
/// never an address, an account id, a token or an exception message: the only values are counts, fixed codes and exception type names. The existing
/// erasure logs (of Auth and of Main) keep writing the former user id, as for every deletion.
/// </summary>
public static partial class UnverifiedRemovalLog
{
    [LoggerMessage(EventId = 3911, Level = LogLevel.Information, Message = "Unverified account removal run finished. Mode={Mode} GivenMoment={GivenMoment} Due={Due} Removed={Removed} KeptListing={KeptListing} KeptContactRequest={KeptContactRequest} KeptVerifiedInMain={KeptVerifiedInMain} KeptChanged={KeptChanged} KeptFreshLink={KeptFreshLink} KeptUnclear={KeptUnclear} Failed={Failed} DurationMs={DurationMs}")]
    public static partial void RunFinished(
        ILogger logger, UnverifiedRemovalMode mode, int givenMoment, int due, int removed, int keptListing, int keptContactRequest, int keptVerifiedInMain,
        int keptChanged, int keptFreshLink, int keptUnclear, int failed, long durationMs);

    [LoggerMessage(EventId = 3912, Level = LogLevel.Error, Message = "Unverified account removal did not run: the clock of this service and the clock of the database differ by more than the allowed time. DifferenceSeconds={DifferenceSeconds}")]
    public static partial void ClocksDiffer(ILogger logger, long differenceSeconds);

    [LoggerMessage(EventId = 3913, Level = LogLevel.Error, Message = "Unverified account removal stopped: more accounts are due than the safety limit allows, nobody was removed. Due={Due} StopAbove={StopAbove}")]
    public static partial void StoppedByCount(ILogger logger, int due, int stopAbove);

    [LoggerMessage(EventId = 3914, Level = LogLevel.Warning, Message = "Unverified account removal ended early: Main gave no clear answer, nobody was removed. The next run is in one hour.")]
    public static partial void MainNotAvailable(ILogger logger);

    [LoggerMessage(EventId = 3915, Level = LogLevel.Debug, Message = "Unverified account removal skipped: the next run is not due yet, or another instance holds it.")]
    public static partial void NotDue(ILogger logger);

    [LoggerMessage(EventId = 3916, Level = LogLevel.Warning, Message = "A removal check question to Main had no clear answer, so the account is kept. Reason={Reason}")]
    public static partial void MainAnswerUnclear(ILogger logger, string reason);

    [LoggerMessage(EventId = 3917, Level = LogLevel.Error, Message = "An unverified account removal step failed; the account is kept and the work goes on later. Stage={Stage} ExceptionType={ExceptionType}")]
    public static partial void Failed(ILogger logger, string stage, string exceptionType);
}
