using AiAnalysis.Domain;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.Application.Chain;

/// <summary>
/// Makes the model's <c>authorFacts</c> safe to embed (ADR-0026): one line, at most 400 characters (cut at a word), and scrubbed again,
/// because the model could repeat a number it built from spelled-out digits or a contact that slipped through.
/// </summary>
public static class AuthorFacts
{
    /// <summary>Cleans the raw facts; <see langword="null"/> when nothing is left. <paramref name="scrubbed"/> counts what the scrubber removed.</summary>
    public static string? Clean(string? raw, out ScrubCounts scrubbed)
    {
        scrubbed = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var text = Clip(EmbeddingText.Normalize(raw), TraitLimits.MaxAuthorFactsLength);
        var result = AuthorTextScrubber.Scrub(text, TraitLimits.MaxAuthorFactsLength, keepLineBreaks: false);
        scrubbed = result.Counts;
        return result.Text;
    }

    private static string Clip(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        if (text[maxLength] == ' ')
        {
            return text[..maxLength].TrimEnd();
        }

        var space = text.LastIndexOf(' ', maxLength - 1);
        return space > 0 ? text[..space].TrimEnd() : text[..maxLength];
    }
}
