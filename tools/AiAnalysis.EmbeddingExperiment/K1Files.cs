using System.Text.Json;
using AiAnalysis.Domain;

namespace AiAnalysis.EmbeddingExperiment;

/// <summary>The labels of the K1 listings: <c>ref</c> (P1L, P1F, D8), <c>pair</c> number and <c>id</c> from the K1 listings file. Other members of that file are not read.</summary>
internal sealed record K1Label(string Ref, int? Pair, ListingKind Kind, Guid Id);

/// <summary>Reads the K1 listings file (outside the repository) for the labels of the listings and the true pairs.</summary>
internal static class K1Files
{
    public static IReadOnlyList<K1Label> ReadLabels(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new ExperimentException("The K1 listings file is not valid JSON.");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ExperimentException("The K1 listings file must be a JSON object keyed by label.");
            }

            var labels = new List<K1Label>();
            foreach (var property in document.RootElement.EnumerateObject())
            {
                var entry = property.Value;
                var refName = property.Name;
                if (refName.Length > 12 || !refName.All(char.IsAsciiLetterOrDigit))
                {
                    throw new ExperimentException("A K1 label is not a short alphanumeric name.");
                }

                var kind = entry.TryGetProperty("type", out var type) && Enum.TryParse<ListingKind>(type.GetString(), out var parsed) && Enum.IsDefined(parsed)
                    ? parsed
                    : throw new ExperimentException("A K1 listing has no valid type.");
                var id = entry.TryGetProperty("id", out var idElement) && Guid.TryParse(idElement.GetString(), out var guid)
                    ? guid
                    : throw new ExperimentException("A K1 listing has no valid id.");
                int? pair = entry.TryGetProperty("pair", out var pairElement) && pairElement.ValueKind == JsonValueKind.Number ? pairElement.GetInt32() : null;
                labels.Add(new K1Label(refName, pair, kind, id));
            }

            return labels;
        }
    }
}
