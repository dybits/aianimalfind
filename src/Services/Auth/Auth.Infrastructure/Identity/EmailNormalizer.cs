using System.Buffers;
using System.Globalization;
using System.Text;

namespace Auth.Infrastructure.Identity;

/// <summary>
/// Normalises email addresses (BR-4: one account per address). The key is trimmed, Unicode NFKC normalised and lower
/// case. NFKC folds the variants that the database collation (case- and width-insensitive) treats as equal anyway, such
/// as full-width letters and compatibility forms, so the application and the unique index agree on what "the same
/// address" means, and a look-alike can neither register as a second account nor log in as the first one through a
/// different spelling. Composed and decomposed accents become one spelling.
/// </summary>
public static class EmailNormalizer
{
    /// <summary>The maximum length of an email address (RFC 5321).</summary>
    public const int MaxLength = 254;

    /// <summary>Returns the normalised key; <see langword="null"/> and blank input become an empty string.</summary>
    public static string Normalize(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return string.Empty;
        }

        var trimmed = email.Trim();
        string composed;
        try
        {
            composed = trimmed.Normalize(NormalizationForm.FormKC);
        }
        catch (ArgumentException)
        {
            // Invalid UTF-16 (a lone surrogate): leave the text as it is; the validator rejects it.
            composed = trimmed;
        }

        return composed.ToLowerInvariant().Trim();
    }

    /// <summary>
    /// True when the text contains a character that a person cannot see or type as part of an address: whitespace and
    /// separators, control characters (Cc), format characters such as zero-width and bidirectional marks (Cf),
    /// surrogate halves that do not form a pair or the replacement character (invalid text), or private-use characters.
    /// </summary>
    public static bool ContainsInvisibleOrControlCharacters(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var index = 0;
        while (index < text.Length)
        {
            if (Rune.DecodeFromUtf16(text.AsSpan(index), out var rune, out var consumed) != OperationStatus.Done
                || rune == Rune.ReplacementChar)
            {
                return true;
            }

            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control
                or UnicodeCategory.Format
                or UnicodeCategory.Surrogate
                or UnicodeCategory.PrivateUse
                or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.SpaceSeparator)
            {
                return true;
            }

            index += consumed;
        }

        return false;
    }
}
