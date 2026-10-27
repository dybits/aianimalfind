using System.Globalization;

namespace AIAnimalFind.Web.Auth.Account;

/// <summary>
/// The address of the public "your account was deleted" page and the strict rules for its <c>at</c> value (the deletion time as UTC,
/// <c>yyyy-MM-ddTHH:mmZ</c>). The value is only shown when it parses exactly and is not in the future; otherwise the page leaves it out.
/// It carries no personal data.
/// </summary>
internal static class DeletionConfirmation
{
    /// <summary>The page the person lands on after the deletion.</summary>
    public const string Path = "/account/deleted";

    /// <summary>The exact format of the <c>at</c> query value.</summary>
    public const string AtFormat = "yyyy-MM-dd'T'HH:mm'Z'";

    /// <summary>The length of a valid value ("2026-10-27T10:15Z"): a looser input is refused before it is parsed.</summary>
    private const int ValueLength = 17;

    /// <summary>The redirect target for a deletion at the given time (the time is cut to whole minutes in UTC).</summary>
    public static string Link(DateTimeOffset deletedAt) =>
        $"{Path}?at={Uri.EscapeDataString(deletedAt.UtcDateTime.ToString(AtFormat, CultureInfo.InvariantCulture))}";

    /// <summary>Parses <c>at</c> strictly; <see langword="false"/> for anything else than the exact format, and for a time after <paramref name="now"/>.</summary>
    public static bool TryParseAt(string? value, DateTimeOffset now, out DateTimeOffset at)
    {
        at = default;
        if (string.IsNullOrEmpty(value) || value.Length != ValueLength)
        {
            return false;
        }

        if (!DateTimeOffset.TryParseExact(value, AtFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
        {
            return false;
        }

        // A future time is not a deletion time (a made-up link must not show a date that has not happened). The current minute counts as the past.
        if (parsed > now)
        {
            return false;
        }

        at = parsed;
        return true;
    }
}
