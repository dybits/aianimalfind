using System.Globalization;

namespace AIAnimalFind.Web.Auth;

/// <summary>Reads Auth's <c>Retry-After</c> header (delta-seconds) and writes the wait in words (US-7).</summary>
internal static class RetryAfter
{
    /// <summary>The longest wait Web believes (one day); anything longer is treated as no usable header.</summary>
    internal const int MaxSeconds = 86_400;

    private const int SecondsLimit = 120;

    /// <summary>
    /// Parses a delta-seconds value. A missing value, text, an HTTP date, zero, a negative number or a number above one day
    /// gives <see langword="null"/>.
    /// </summary>
    public static TimeSpan? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || seconds is < 1 or > MaxSeconds)
        {
            return null;
        }

        return TimeSpan.FromSeconds(seconds);
    }

    /// <summary>"N seconds" up to and including 120 seconds, otherwise whole minutes rounded up ("30 minutes").</summary>
    public static string Describe(TimeSpan wait)
    {
        var seconds = (long)Math.Ceiling(wait.TotalSeconds);
        if (seconds <= SecondsLimit)
        {
            seconds = Math.Max(seconds, 1);
            return seconds == 1 ? "1 second" : string.Create(CultureInfo.InvariantCulture, $"{seconds} seconds");
        }

        var minutes = (seconds + 59) / 60;
        return minutes == 1 ? "1 minute" : string.Create(CultureInfo.InvariantCulture, $"{minutes} minutes");
    }
}
