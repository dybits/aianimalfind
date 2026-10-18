using System.Buffers;
using System.Globalization;
using System.Text;

namespace Main.Domain.Moderation;

/// <summary>Checks user free text for characters that can make it read differently from what it is (SEC-F5D-01, FEAT-006).</summary>
public static class FreeText
{
    /// <summary>
    /// True when the text has a control character (category Cc), a format character (Cf: bidi overrides and isolates, zero-width
    /// characters and joiners, byte order mark, tag characters outside the BMP) or a lone surrogate. The text is scanned by code point.
    /// Plain spaces are fine; newlines, carriage returns and tabs only when <paramref name="allowLineBreaks"/> is set.
    /// </summary>
    public static bool HasUnsafeCharacters(string text, bool allowLineBreaks)
    {
        ArgumentNullException.ThrowIfNull(text);

        var remaining = text.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out var rune, out var consumed) != OperationStatus.Done)
            {
                return true;
            }

            var category = Rune.GetUnicodeCategory(rune);
            if (category == UnicodeCategory.Format)
            {
                return true;
            }

            if (category == UnicodeCategory.Control && !(allowLineBreaks && rune.Value is '\n' or '\r' or '\t'))
            {
                return true;
            }

            remaining = remaining[consumed..];
        }

        return false;
    }
}
