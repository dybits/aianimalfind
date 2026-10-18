using System.Buffers;
using System.Globalization;
using System.Text;

namespace AIAnimalFind.Web.Main;

/// <summary>
/// Web's early check for text that hides control or format characters (FEAT-006): the same rule as Main's <c>FreeText</c> (Cc and Cf by
/// code point, lone surrogates; line breaks and tabs only where allowed). Main stays the authority and checks the raw values again.
/// </summary>
internal static class UnsafeText
{
    public static bool HasUnsafeCharacters(string? text, bool allowLineBreaks)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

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
