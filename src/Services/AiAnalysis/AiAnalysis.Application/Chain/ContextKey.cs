using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AiAnalysis.Domain;

namespace AiAnalysis.Application.Chain;

/// <summary>
/// The cache key of the context step (ADR-0026): SHA-256 over the prompt version, the model, the species and the five cleaned author values.
/// It does not depend on the photos, so a photo edit never re-runs the step and a text edit costs exactly one call (none when the cleaned
/// text is unchanged). The values are encoded as a JSON array, so the encoding is unambiguous and stable.
/// </summary>
public static class ContextKey
{
    public static byte[] Compute(string promptVersion, string modelId, SpeciesKind species, AuthorText text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(promptVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentNullException.ThrowIfNull(text);

        object?[] values =
        [
            species.ToString().ToLowerInvariant(),
            text.Description,
            text.Breed,
            text.Colour,
            text.Size?.ToString(),
            text.Collar?.ToString(),
        ];

        var canonical = promptVersion + "\n" + modelId + "\n" + JsonSerializer.Serialize(values);
        return SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
    }
}
