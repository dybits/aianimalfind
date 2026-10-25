using System.Buffers;
using System.Globalization;
using System.Text;

namespace AIAnimalFind.Web.Places;

/// <summary>One place the address search found: a long label for the list, a short name for the "Area name" field, and the point (5 decimals).</summary>
/// <param name="Label">The full place description as the geocoder gives it, cleaned of control and format characters (at most 200 characters).</param>
/// <param name="ShortName">A short place name that already follows the area-name rules (3 to 100 characters), or empty when none can be made.</param>
/// <param name="Latitude">Degrees north, rounded to 5 decimals.</param>
/// <param name="Longitude">Degrees east, rounded to 5 decimals.</param>
internal sealed record PlaceSuggestion(string Label, string ShortName, double Latitude, double Longitude);

/// <summary>How a call to the geocoder ended.</summary>
internal enum ProviderOutcomeKind
{
    /// <summary>An answer that could be read (it may have no places).</summary>
    Found,

    /// <summary>The geocoder refused to serve us (403 or 429): the caller stops sending requests for a while.</summary>
    Refused,

    /// <summary>No usable answer: timeout, server error, redirect, an unreadable or oversized body.</summary>
    Unavailable,
}

/// <summary>The result of one geocoder call. <see cref="Reason"/> is a short fixed word for logs (never text from the query or the answer).</summary>
internal sealed record ProviderResult(ProviderOutcomeKind Kind, IReadOnlyList<PlaceSuggestion> Items, string? Reason = null, int? StatusCode = null)
{
    public static ProviderResult Found(IReadOnlyList<PlaceSuggestion> items) => new(ProviderOutcomeKind.Found, items);

    public static ProviderResult Refused(int statusCode) => new(ProviderOutcomeKind.Refused, [], $"http-{statusCode}", statusCode);

    public static ProviderResult Unavailable(string reason, int? statusCode = null) => new(ProviderOutcomeKind.Unavailable, [], reason, statusCode);
}

/// <summary>Text that comes from outside (a geocoder) and is shown or prefilled: stripped of anything that hides or reorders characters.</summary>
internal static class PlaceText
{
    /// <summary>The longest label kept.</summary>
    public const int MaxLabelLength = 200;

    /// <summary>The longest short name kept (the area name limit).</summary>
    public const int MaxShortNameLength = 100;

    /// <summary>
    /// Removes control and format characters (which include the bidi controls) and lone surrogates, turns line breaks and tabs into a
    /// space, collapses runs of white space, trims, and cuts the result to <paramref name="maxLength"/> UTF-16 units without splitting a pair.
    /// </summary>
    public static string Clean(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(Math.Min(text.Length, maxLength));
        var pendingSpace = false;
        var remaining = text.AsSpan();
        while (!remaining.IsEmpty)
        {
            var status = Rune.DecodeFromUtf16(remaining, out var rune, out var consumed);
            remaining = remaining[consumed..];
            if (status != OperationStatus.Done)
            {
                continue;
            }

            var category = Rune.GetUnicodeCategory(rune);
            if (rune.Value is '\n' or '\r' or '\t' || Rune.IsWhiteSpace(rune))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (category is UnicodeCategory.Control or UnicodeCategory.Format)
            {
                continue;
            }

            var width = rune.Utf16SequenceLength + (pendingSpace ? 1 : 0);
            if (builder.Length + width > maxLength)
            {
                break;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(rune.ToString());
        }

        return builder.ToString().Trim();
    }

    /// <summary>A short name as the "Area name" field accepts it: cleaned, 3 to 100 characters and at least one letter or digit; otherwise empty.</summary>
    public static string ShortName(string? text)
    {
        var cleaned = Clean(text, MaxShortNameLength);
        return cleaned.Length >= 3 && cleaned.Any(char.IsLetterOrDigit) ? cleaned : string.Empty;
    }
}
