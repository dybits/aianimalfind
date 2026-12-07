using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AiAnalysis.Domain;

namespace AiAnalysis.Application.Chain;

/// <summary>
/// The canonical English text that is embedded (ADR-0017 as amended by ADR-0042, version 2): <c>"{species}. {breed}. {c1, c2}. {size}. {collar}. {markings}. {description}. {reporter facts}."</c>
/// without labels, unknown or empty parts omitted. The same merged traits always give the same text and
/// the same hash, so an unchanged trait set costs no embedding call (BR-13). Alternatives are not part of the text.
/// </summary>
public static class EmbeddingText
{
    private const string Unknown = "unknown";

    /// <summary>
    /// The version of the text format (FEAT-032, ADR-0042). Version 1 is the labelled text and keeps the bare model id as the stored embedding id;
    /// any other version is part of the id, so vectors made from different texts are never compared by the SQL <c>ModelId</c> filter.
    /// </summary>
    public const int Version = 2;

    /// <summary>The id stored with an embedding: the provider's model id for text version 1, <c>"{model}/t{version}"</c> otherwise.</summary>
    public static string EmbeddingId(string modelId) => EmbeddingId(modelId, Version);

    /// <summary>The embedding id for a given text version (the rule behind <see cref="EmbeddingId(string)"/>; also what the tests pin for version 2).</summary>
    public static string EmbeddingId(string modelId, int version)
    {
        ArgumentException.ThrowIfNullOrEmpty(modelId);

        return version == 1 ? modelId : string.Create(CultureInfo.InvariantCulture, $"{modelId}/t{version}");
    }

    /// <summary>
    /// Builds the label-free text (text version 2, FEAT-032): the species word first, then breed, colours, size, collar, markings, the description and the
    /// reporter facts, each as its own sentence without a label; unknown or empty parts are left out.
    /// </summary>
    public static string Build(MergedTraits traits, string? authorFacts = null)
    {
        ArgumentNullException.ThrowIfNull(traits);

        var parts = new List<string>
        {
            traits.Species is { } s ? s.Value.ToString().ToLowerInvariant() : "animal",
        };
        Add(parts, traits.BreedGuess?.Value);
        var colours = traits.PrimaryColours.Select(colour => colour.Value).ToList();
        Add(parts, colours.Count == 0 ? null : string.Join(", ", colours));
        Add(parts, traits.Size is { } z ? z.Value.ToString().ToLowerInvariant() : null);
        if (traits.Collar is { } c)
        {
            Add(parts, c.Value == CollarState.Yes ? (string.IsNullOrWhiteSpace(traits.CollarDescription) ? "collar" : traits.CollarDescription) : "no collar");
        }

        Add(parts, traits.Markings?.Value);
        Add(parts, traits.Description);
        Add(parts, authorFacts);

        return Normalize(string.Join(". ", parts.Select(part => part.Trim().TrimEnd('.'))) + ".");
    }

    private static void Add(List<string> parts, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && !string.Equals(value.Trim(), Unknown, StringComparison.OrdinalIgnoreCase) && !string.Equals(value.Trim(), "none", StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(value);
        }
    }

    /// <summary>SHA-256 of the UTF-8 text.</summary>
    public static byte[] Hash(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return SHA256.HashData(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>One space between words, no line breaks and no control characters: model output cannot change the layout of the text.</summary>
    public static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        var space = false;
        foreach (var character in text)
        {
            if (char.IsWhiteSpace(character) || char.IsControl(character))
            {
                space = builder.Length > 0;
                continue;
            }

            if (space)
            {
                builder.Append(' ');
                space = false;
            }

            builder.Append(character);
        }

        return builder.ToString();
    }
}
