namespace AiAnalysis.Application;

/// <summary>The one daily run (00:15 UTC): deferred work waits for the next one.</summary>
public static class DailySchedule
{
    /// <summary>The time of day (UTC) of the daily run.</summary>
    public static readonly TimeSpan RunTime = new(0, 15, 0);

    /// <summary>The next 00:15 UTC after <paramref name="now"/>.</summary>
    public static DateTimeOffset NextRun(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        var today = new DateTimeOffset(utc.Year, utc.Month, utc.Day, 0, 0, 0, TimeSpan.Zero) + RunTime;
        return today > utc ? today : today.AddDays(1);
    }

    /// <summary>The UTC day of an instant.</summary>
    public static DateOnly DayOf(DateTimeOffset now) => DateOnly.FromDateTime(now.UtcDateTime);
}
