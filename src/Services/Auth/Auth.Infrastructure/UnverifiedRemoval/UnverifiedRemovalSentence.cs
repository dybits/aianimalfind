using System.Globalization;

namespace Auth.Infrastructure.UnverifiedRemoval;

/// <summary>
/// The one sentence of the verification mail about the removal rule (FEAT-040, D7). The web pages have their own function for their own
/// sentence (<c>RemovalNotice</c>); both say "after", never "until", and both show the date in UTC.
/// </summary>
internal static class UnverifiedRemovalSentence
{
    /// <summary>The date format: seconds are cut off, UTC, invariant.</summary>
    internal const string DateFormat = "d MMMM yyyy, HH:mm 'UTC'";

    /// <summary>The line for a moment that has not come yet.</summary>
    public static string Format(DateTimeOffset dueAt, DateTimeOffset now) =>
        dueAt <= now
            ? "This account is due for removal. Confirm now to keep it."
            : "If this address is not verified by " + Date(dueAt) + ", the account is deleted. A new link does not extend this time.";

    /// <summary>The moment as text, for example <c>24 December 2026, 12:00 UTC</c>.</summary>
    internal static string Date(DateTimeOffset moment) =>
        moment.ToUniversalTime().ToString(DateFormat, CultureInfo.InvariantCulture);
}
