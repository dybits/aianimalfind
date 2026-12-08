using System.Globalization;

namespace Main.Application.Moderation.MatchFeedback;

/// <summary>
/// The window of ISO weeks (Monday 00:00 UTC to the next Monday 00:00 UTC) of the weekly match feedback view (FEAT-034). Pure: no clock, no
/// database. The window ends with the current week; <see cref="To"/> is exclusive. Events are bucketed by their UTC instant, so an offset
/// can never move an event into another week.
/// </summary>
public sealed class IsoWeekWindow
{
    /// <summary>The number of weeks the view shows.</summary>
    public const int DefaultWeeks = 12;

    private IsoWeekWindow(DateTimeOffset from, DateTimeOffset to, IReadOnlyList<DateOnly> weekStarts)
    {
        From = from;
        To = to;
        WeekStarts = weekStarts;
    }

    /// <summary>Monday 00:00 UTC of the oldest week (inclusive).</summary>
    public DateTimeOffset From { get; }

    /// <summary>Monday 00:00 UTC of the week after the current one (exclusive).</summary>
    public DateTimeOffset To { get; }

    /// <summary>The Mondays of the weeks, oldest first; the last one is the current week.</summary>
    public IReadOnlyList<DateOnly> WeekStarts { get; }

    /// <summary>Builds the window that ends with the week that contains <paramref name="now"/>.</summary>
    public static IsoWeekWindow For(DateTimeOffset now, int weeks = DefaultWeeks)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(weeks, 1);

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var currentMonday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var firstMonday = currentMonday.AddDays(-7 * (weeks - 1));
        var starts = Enumerable.Range(0, weeks).Select(index => firstMonday.AddDays(7 * index)).ToList();

        return new IsoWeekWindow(ToUtc(firstMonday), ToUtc(currentMonday.AddDays(7)), starts);
    }

    /// <summary>The ISO 8601 label of the week that starts on <paramref name="monday"/>, for example <c>2026-W53</c> (ISO year, not calendar year).</summary>
    public static string Label(DateOnly monday) =>
        string.Create(CultureInfo.InvariantCulture, $"{ISOWeek.GetYear(monday.ToDateTime(TimeOnly.MinValue)):0000}-W{ISOWeek.GetWeekOfYear(monday.ToDateTime(TimeOnly.MinValue)):00}");

    /// <summary>Counts the events per week (index as in <see cref="WeekStarts"/>); events outside <c>[From, To)</c> are ignored.</summary>
    public int[] Bucket(IEnumerable<DateTimeOffset> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        var counts = new int[WeekStarts.Count];
        foreach (var at in events)
        {
            var utc = at.ToUniversalTime();
            if (utc < From || utc >= To)
            {
                continue;
            }

            var index = (DateOnly.FromDateTime(utc.UtcDateTime).DayNumber - WeekStarts[0].DayNumber) / 7;
            counts[index]++;
        }

        return counts;
    }

    private static DateTimeOffset ToUtc(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
}
