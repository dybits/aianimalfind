using System.Globalization;

namespace Main.Domain.Moderation;

/// <summary>Checks user free text for characters that can make it read differently from what it is (SEC-F5D-01).</summary>
public static class FreeText
{
    /// <summary>
    /// True when the text has a control character (category Cc) or a format character (Cf: bidi overrides and isolates, zero-width
    /// characters). Plain spaces are fine; newlines, carriage returns and tabs only when <paramref name="allowLineBreaks"/> is set.
    /// </summary>
    public static bool HasUnsafeCharacters(string text, bool allowLineBreaks)
    {
        ArgumentNullException.ThrowIfNull(text);

        foreach (var character in text)
        {
            var category = char.GetUnicodeCategory(character);
            if (category == UnicodeCategory.Format)
            {
                return true;
            }

            if (category == UnicodeCategory.Control && !(allowLineBreaks && character is '\n' or '\r' or '\t'))
            {
                return true;
            }
        }

        return false;
    }
}
