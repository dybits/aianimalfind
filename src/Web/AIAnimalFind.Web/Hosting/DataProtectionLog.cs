namespace AIAnimalFind.Web.Hosting;

/// <summary>Operational log lines of the Data Protection key ring (FEAT-018, ids 7703 and 7704). No address, no key id, no exception text.</summary>
internal static partial class DataProtectionLog
{
    [LoggerMessage(EventId = 7703, Level = LogLevel.Error, Message = "The Data Protection key ring in Azure cannot be used ({Reason}); Development continues with a local key ring that is lost on restart.")]
    public static partial void FellBackInDevelopment(ILogger logger, KeyRingFailure reason);

    [LoggerMessage(EventId = 7704, Level = LogLevel.Information, Message = "The Data Protection key ring was checked: stored keys {StoredKeys}, usable {UsableKeys}.")]
    public static partial void Checked(ILogger logger, int storedKeys, int usableKeys);
}
