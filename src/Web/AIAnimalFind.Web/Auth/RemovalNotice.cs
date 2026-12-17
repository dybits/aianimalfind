using System.Globalization;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// The one sentence about the days left of an unverified account (FEAT-040, ADR-0043, D7 and 02-architecture 2.7). Pure: the clock is passed in, so a page and a
/// test use the same rule. The cookie holds the <b>moment</b>, never the number, so the sentence is made fresh at every view. "After", never "until". The mail
/// has its own function in Auth with the same format (<c>d MMMM yyyy, HH:mm 'UTC'</c>, invariant, seconds cut off).
/// </summary>
internal static class RemovalNotice
{
    /// <summary>The date format: seconds are cut off, UTC, invariant.</summary>
    internal const string DateFormat = "d MMMM yyyy, HH:mm 'UTC'";

    /// <summary>The sentence for a stored moment, or <see langword="null"/> when there is none (nothing is said then).</summary>
    public static string? For(DateTimeOffset? dueAt, DateTimeOffset now)
    {
        if (dueAt is not { } due)
        {
            return null;
        }

        var left = due - now;
        if (left <= TimeSpan.Zero)
        {
            return "Account is due for removal. This can happen at any moment. Verify your e-mail now to keep it.";
        }

        return left <= TimeSpan.FromHours(24)
            ? $"Less than a day left: account will be deleted after {Date(due)} unless you verify your e-mail."
            : $"Account will be deleted in {Days(left).ToString(CultureInfo.InvariantCulture)} days (after {Date(due)}) unless you verify your e-mail.";
    }

    /// <summary>The moment as text, for example <c>24 December 2026, 12:00 UTC</c>.</summary>
    public static string Date(DateTimeOffset moment) =>
        moment.ToUniversalTime().ToString(DateFormat, CultureInfo.InvariantCulture);

    /// <summary>The whole days of a time left of more than 24 hours, rounded <b>up</b> (7 days = 7, 6 days and 1 second = 7, 24 hours and 1 second = 2).</summary>
    public static long Days(TimeSpan left) => (left.Ticks + TimeSpan.TicksPerDay - 1) / TimeSpan.TicksPerDay;
}
