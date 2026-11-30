namespace Main.Domain.MatchNotices;

/// <summary>The pure rules of the match e-mails (FEAT-025): the strong line, the UTC day of the cap, the carry age.</summary>
public static class MatchNoticeRules
{
    /// <summary>
    /// <see langword="true"/> when the whole percentage a match card shows reaches the line. The caller passes the percentage the card shows
    /// (the FEAT-022 rounding, <c>VectorMatches.PercentOf</c>), so the page and the mail agree: 79 is not strong at 80, 80 is.
    /// </summary>
    public static bool IsStrong(int shownPercent, int linePercent) => shownPercent >= linePercent;

    /// <summary>00:00 UTC of the day of <paramref name="now"/>: where the daily cap window starts.</summary>
    public static DateTimeOffset UtcDayStart(DateTimeOffset now)
    {
        var utc = now.UtcDateTime;
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, 0, 0, 0, TimeSpan.Zero);
    }

    /// <summary>00:00 UTC of the next day: when pending notices over the cap get new room.</summary>
    public static DateTimeOffset NextUtcDayStart(DateTimeOffset now) => UtcDayStart(now).AddDays(1);

    /// <summary><see langword="true"/> when a pending notice is older than <paramref name="maxAgeDays"/> days (exactly that old is still fine).</summary>
    public static bool IsExpired(DateTimeOffset detectedAt, DateTimeOffset now, int maxAgeDays) =>
        now - detectedAt > TimeSpan.FromDays(maxAgeDays);
}
