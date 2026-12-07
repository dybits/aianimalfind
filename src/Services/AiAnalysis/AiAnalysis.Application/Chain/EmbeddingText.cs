using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AiAnalysis.Domain;

namespace AiAnalysis.Application.Chain;

/// <summary>
/// The canonical English text that is embedded (ADR-0017): <c>"{species}. Breed guess: {breed}. Colours: {c1, c2}. Size: {size}.
/// Collar: {collar} {collarDescription}. Markings: {markings}. {description}"</c>. The same merged traits always give the same text and
/// the same hash, so an unchanged trait set costs no embedding call (BR-13). Alternatives are not part of the text.
/// </summary>
public static class EmbeddingText
{
    private const string Unknown = "unknown";

    /// <summary>
    /// The version of the text format (FEAT-032, ADR-0042). Version 1 is the labelled text and keeps the bare model id as the stored embedding id;
    /// any other version is part of the id, so vectors made from different texts are never compared by the SQL <c>ModelId</c> filter.
    /// </summary>
    public const int Version = 1;

    /// <summary>The id stored with an embedding: the provider's model id for text version 1, <c>"{model}/t{version}"</c> otherwise.</summary>
    public static string EmbeddingId(string modelId) => EmbeddingId(modelId, Version);

    /// <summary>The embedding id for a given text version (the rule behind <see cref="EmbeddingId(string)"/>; also what the tests pin for version 2).</summary>
    public static string EmbeddingId(string modelId, int version)
    {
        ArgumentException.ThrowIfNullOrEmpty(modelId);

        return version == 1 ? modelId : string.Create(CultureInfo.InvariantCulture, $"{modelId}/t{version}");
    }

    /// <summary>Builds the text. When <paramref name="authorFacts"/> holds facts they follow as <c> Reporter notes: {facts}</c> (ADR-0026); without them the text is exactly the pre-FEAT-016 text.</summary>
    public static string Build(MergedTraits traits, string? authorFacts = null)
    {
        ArgumentNullException.ThrowIfNull(traits);

        var species = traits.Species is { } s ? s.Value.ToString().ToLowerInvariant() : "animal";
        var breed = traits.BreedGuess?.Value ?? Unknown;
        var colours = traits.PrimaryColours.Select(colour => colour.Value).ToList();
        var colourText = colours.Count == 0 ? Unknown : string.Join(", ", colours);
        var size = traits.Size is { } z ? z.Value.ToString().ToLowerInvariant() : Unknown;
        var collar = traits.Collar is { } c ? (c.Value == CollarState.Yes ? "yes" : "no") : Unknown;
        var collarDescription = string.IsNullOrWhiteSpace(traits.CollarDescription) ? string.Empty : " " + traits.CollarDescription;
        var markings = traits.Markings?.Value ?? "none";

        var text = string.Create(
            CultureInfo.InvariantCulture,
            $"{species}. Breed guess: {breed}. Colours: {colourText}. Size: {size}. Collar: {collar}{collarDescription}. Markings: {markings}. {traits.Description}");

        if (!string.IsNullOrWhiteSpace(authorFacts))
        {
            text += " Reporter notes: " + authorFacts;
        }

        return Normalize(text);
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
