namespace AIAnimalFind.Web.Main;

/// <summary>The outcome of <see cref="ChipInput.Check"/>.</summary>
public enum ChipInputCheck
{
    /// <summary>Empty or a valid chip number (spaces and dashes are ignored).</summary>
    Ok,

    /// <summary>A character other than a letter, digit, space or dash.</summary>
    Characters,

    /// <summary>Longer than 64 characters as typed, or longer than 23 once spaces and dashes are removed.</summary>
    TooLong,
}

/// <summary>
/// The chip number rule as the form sees it (FEAT-017 US-1). It mirrors the rule of the Main service, which stays the authority: Web does not reference
/// Main's code (ADR-0014), so the numbers are copied here and pinned by a test. The input is never logged or put into a URL.
/// </summary>
public static class ChipInput
{
    /// <summary>The longest number once separators are removed.</summary>
    public const int MaxLength = 23;

    /// <summary>The longest raw input (spaces and dashes included).</summary>
    public const int MaxRawLength = 64;

    /// <summary>Checks what the person typed.</summary>
    public static ChipInputCheck Check(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return ChipInputCheck.Ok;
        }

        if (raw.Length > MaxRawLength)
        {
            return ChipInputCheck.TooLong;
        }

        var length = 0;
        foreach (var c in raw)
        {
            // The same rule as Main: invisible format characters (category Cf) are dropped.
            if (char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format || IsSeparator(c))
            {
                continue;
            }

            if (!char.IsAsciiLetterOrDigit(c))
            {
                return ChipInputCheck.Characters;
            }

            length++;
        }

        return length > MaxLength ? ChipInputCheck.TooLong : ChipInputCheck.Ok;
    }

    private static bool IsSeparator(char c) =>
        c is ' ' or '\t' or '\u00A0' or '-' or '\u2212' || c is >= '\u2010' and <= '\u2015';
}
