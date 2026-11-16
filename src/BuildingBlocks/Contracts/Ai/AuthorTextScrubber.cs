using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AIAnimalFind.Contracts.Ai;

/// <summary>
/// Cuts e-mail addresses, phone numbers, links and <c>@handle</c>s out of the text the author wrote, before it is sent to the AI (ADR-0026).
/// Pure, linear time (non-backtracking regular expressions and a hand-written phone scanner), never throws, never logs.
/// Removed text is not replaced by a placeholder. The original and the removed values are never returned, only <see cref="ScrubCounts"/>.
/// </summary>
public static class AuthorTextScrubber
{
    // A bare domain is removed only when its top-level domain is on this list, or a path follows. One list, easy to review.
    private static readonly string[] _knownTlds =
    [
        // generic and common
        "com", "org", "net", "edu", "gov", "info", "io", "me", "eu", "biz", "xyz", "app", "dev", "tv", "cc", "co", "ly", "gl",
        "shop", "online", "site", "store", "page", "link", "top", "club", "live", "blog", "tech", "cloud",
        // all EU and EEA country domains
        "at", "be", "bg", "hr", "cy", "cz", "dk", "ee", "fi", "fr", "de", "gr", "hu", "ie", "it", "lv", "lt", "lu", "mt", "nl", "pl", "pt", "ro", "sk", "si", "es", "se", "is", "li", "no",
        // other common country domains
        "uk", "us", "ch", "ca", "au", "nz", "jp", "cn", "kr", "in", "br", "mx", "tr", "il", "ae", "za", "ru", "by", "ua",
    ];

    private const RegexOptions Options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
    private const string Label = @"[\p{L}\p{N}\-]+";
    private const string TrailingPunctuationChars = ".,;:!?)]}\"'";

    private static readonly Regex _tag = new(@"<\s*/?\s*reporter_notes(?:\s*/?\s*>)?", Options);

    private static readonly Regex _email = new(
        @"[\p{L}\p{N}._%+\-]+(?:\s*[\(\[]\s*at\s*[\)\]]\s*|@)" + Label + @"(?:(?:\s*[\(\[]\s*dot\s*[\)\]]\s*|\.)" + Label + ")+", Options);

    private static readonly Regex _link = new(
        @"(?:(?:https?|ftp)://|www\.)[^\s]+" +
        @"|\b(?:" + Label + @"\.)+(?:" + string.Join('|', _knownTlds) + @")\b(?:/[^\s]*)?" +
        @"|\b(?:" + Label + @"\.)+\p{L}{2,}/[^\s]*", Options);

    private static readonly Regex _handle = new(@"(^|[^\p{L}\p{N}_@])@[A-Za-z0-9_.]{2,30}", Options);

    /// <summary>Cleans one text. Returns a null <see cref="ScrubResult.Text"/> when nothing is left.</summary>
    /// <param name="text">The text as the author wrote it.</param>
    /// <param name="maxLength">The cleaned text is clipped to this length (NFKC can make a text longer).</param>
    /// <param name="keepLineBreaks">When false, every line break becomes a space (breed, colour, model facts).</param>
    public static ScrubResult Scrub(string? text, int maxLength, bool keepLineBreaks = true)
    {
        if (string.IsNullOrEmpty(text) || maxLength <= 0)
        {
            return new ScrubResult(null, default);
        }

        var current = Normalise(text);

        // Repeat until the text stops changing, so interleaved tags cannot re-form a delimiter. Every pass that changes the text removes at
        // least 14 characters, so this is bounded by length / 14 linear passes.
        string before;
        do
        {
            before = current;
            current = _tag.Replace(current, string.Empty);
        }
        while (!string.Equals(before, current, StringComparison.Ordinal));

        var email = 0;
        current = _email.Replace(current, _ =>
        {
            email++;
            return string.Empty;
        });

        var link = 0;
        current = _link.Replace(current, match =>
        {
            link++;
            return TrailingPunctuation(match.ValueSpan);
        });

        var handle = 0;
        current = _handle.Replace(current, match =>
        {
            handle++;
            return match.Groups[1].Value + TrailingDots(match.ValueSpan);
        });

        var phone = 0;
        current = RemovePhones(current, ref phone);

        current = CollapseWhitespace(current, keepLineBreaks);
        current = Clip(current, maxLength);

        return new ScrubResult(current.Length == 0 ? null : current, new ScrubCounts(email, phone, link, handle));
    }

    private static string Normalise(string text)
    {
        var builder = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            var c = text[index];
            if (char.IsHighSurrogate(c) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                builder.Append(c).Append(text[++index]);
            }
            else if (!char.IsSurrogate(c))
            {
                builder.Append(c);
            }
        }

        var normalised = builder.ToString().Normalize(NormalizationForm.FormKC);
        builder.Clear();
        for (var index = 0; index < normalised.Length; index++)
        {
            var c = normalised[index];
            switch (char.GetUnicodeCategory(c))
            {
                case UnicodeCategory.Format:
                    break;
                case UnicodeCategory.LineSeparator:
                case UnicodeCategory.ParagraphSeparator:
                    builder.Append('\n');
                    break;
                case UnicodeCategory.Control:
                    if (c == '\r')
                    {
                        builder.Append('\n');
                        if (index + 1 < normalised.Length && normalised[index + 1] == '\n')
                        {
                            index++;
                        }
                    }
                    else
                    {
                        builder.Append(c == '\n' || c == '\u0085' ? '\n' : ' ');
                    }

                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return builder.ToString();
    }

    private static string TrailingPunctuation(ReadOnlySpan<char> value)
    {
        var end = value.Length;
        while (end > 0 && TrailingPunctuationChars.Contains(value[end - 1]))
        {
            end--;
        }

        return value[end..].ToString();
    }

    private static string TrailingDots(ReadOnlySpan<char> value)
    {
        var end = value.Length;
        while (end > 0 && value[end - 1] == '.')
        {
            end--;
        }

        return value[end..].ToString();
    }

    // Hyphen, dots, brackets, comma, underscore, the Unicode dashes (U+2010 to U+2015) and the minus sign (U+2212) that NFKC leaves alone.
    private static bool IsSeparator(char c) =>
        c is '-' or '.' or '(' or ')' or ',' or '_' or '−' or '﹘' or '﹣' || c is >= '‐' and <= '―';

    private static bool NextNonSpaceIsDigit(string text, int from)
    {
        for (var index = from; index < text.Length; index++)
        {
            if (text[index] != ' ')
            {
                return IsDigit(text[index]);
            }
        }

        return false;
    }

    private static bool IsDigit(char c) => char.IsAsciiDigit(c) || char.IsDigit(c);

    private static string RemovePhones(string text, ref int count)
    {
        StringBuilder? builder = null;
        var copiedUpTo = 0;
        var index = 0;
        while (index < text.Length)
        {
            var c = text[index];
            var start = -1;
            if (IsDigit(c))
            {
                start = index;
            }
            else if (c == '+' && index + 1 < text.Length && (IsDigit(text[index + 1]) || (text[index + 1] == '(' && index + 2 < text.Length && IsDigit(text[index + 2]))))
            {
                start = index;
            }
            else if (c == '(' && index + 1 < text.Length && IsDigit(text[index + 1]))
            {
                start = index;
            }

            if (start < 0)
            {
                index++;
                continue;
            }

            var cursor = text[start] == '+' ? start + 1 : start;
            var digits = 0;
            var lastDigitEnd = start;
            var previousIsDigit = false;
            while (cursor < text.Length)
            {
                var ch = text[cursor];
                if (IsDigit(ch))
                {
                    digits++;
                    cursor++;
                    lastDigitEnd = cursor;
                    previousIsDigit = true;
                }
                else if (ch == ' ')
                {
                    cursor++;
                }
                else if (IsSeparator(ch))
                {
                    cursor++;
                    previousIsDigit = false;
                }
                else if (ch == '/' && previousIsDigit && NextNonSpaceIsDigit(text, cursor + 1))
                {
                    // A slash joins two digit groups, also with spaces around it ("555 / 123 / 4567"); "4567 / (555)" does not.
                    cursor++;
                    previousIsDigit = false;
                }
                else
                {
                    break;
                }
            }

            if (digits >= 7)
            {
                builder ??= new StringBuilder(text.Length);
                builder.Append(text, copiedUpTo, start - copiedUpTo);
                copiedUpTo = lastDigitEnd;
                count++;
            }

            index = Math.Max(cursor, start + 1);
        }

        if (builder is null)
        {
            return text;
        }

        builder.Append(text, copiedUpTo, text.Length - copiedUpTo);
        return builder.ToString();
    }

    private static string CollapseWhitespace(string text, bool keepLineBreaks)
    {
        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;
        var pendingBreak = false;
        foreach (var c in text)
        {
            if (c == '\n')
            {
                pendingBreak = true;
            }
            else if (char.IsWhiteSpace(c))
            {
                pendingSpace = true;
            }
            else
            {
                if (builder.Length > 0)
                {
                    if (pendingBreak && keepLineBreaks)
                    {
                        builder.Append('\n');
                    }
                    else if (pendingBreak || pendingSpace)
                    {
                        builder.Append(' ');
                    }
                }

                pendingSpace = false;
                pendingBreak = false;
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private static string Clip(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        var length = maxLength;
        if (char.IsHighSurrogate(text[length - 1]))
        {
            length--;
        }

        return text[..length].TrimEnd();
    }
}
