using System.Globalization;
using System.Text.Json;
using AiAnalysis.Domain;

namespace AiAnalysis.EmbeddingExperiment;

/// <summary>One listing of the read-only export: what the embedding text and the matching read (see the README of AiAnalysis.Evaluation for the SQL).</summary>
internal sealed record ExportedListing(
    Guid Id,
    ListingKind Kind,
    SpeciesKind Species,
    DateOnly OccurredOn,
    double Latitude,
    double Longitude,
    string AuthorRef,
    MergedTraits Traits,
    string? AuthorFacts,
    string? StoredTraitsHash);

/// <summary>The export or the K1 file is not valid. The message names the problem, never a value from the file.</summary>
internal sealed class ExperimentException(string message) : Exception(message);

/// <summary>Reads the export JSON (<c>FOR JSON PATH</c> of the read-only query) and rebuilds the merged traits of every listing. Strict: a missing member is an error.</summary>
internal static class ExportReader
{
    public static IReadOnlyList<ExportedListing> Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new ExperimentException("The export is not valid JSON.");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new ExperimentException("The export must be a JSON array of listings.");
            }

            var result = new List<ExportedListing>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                result.Add(Listing(item));
            }

            if (result.Select(listing => listing.Id).Distinct().Count() != result.Count)
            {
                throw new ExperimentException("A listing id appears twice in the export.");
            }

            return result;
        }
    }

    private static ExportedListing Listing(JsonElement item)
    {
        var id = Guid.TryParse(Text(item, "id"), out var guid) ? guid : throw new ExperimentException("A listing id is not a GUID.");
        var kind = Enum.TryParse<ListingKind>(Number(item, "listingType").ToString(CultureInfo.InvariantCulture), out var parsedKind) && Enum.IsDefined(parsedKind)
            ? parsedKind
            : throw new ExperimentException("A listing type is not known.");
        var species = Enum.TryParse<SpeciesKind>(Number(item, "species").ToString(CultureInfo.InvariantCulture), out var parsedSpecies) && Enum.IsDefined(parsedSpecies)
            ? parsedSpecies
            : throw new ExperimentException("A species is not known.");
        var date = DateOnly.TryParseExact(Text(item, "occurredOn"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate)
            ? parsedDate
            : throw new ExperimentException("A date is not valid.");

        var colours = new List<ColourTrait>();
        if (item.TryGetProperty("colours", out var coloursElement) && coloursElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var colour in coloursElement.EnumerateArray().OrderBy(entry => Number(entry, "ordinal")))
            {
                colours.Add(new ColourTrait(Text(colour, "colour"), Number(colour, "confidence"), Flag(colour, "isAlternative")));
            }
        }

        var traits = new MergedTraits(
            Optional(item, "detectedSpecies", "speciesConfidence", value => Enum.IsDefined((SpeciesKind)(int)value) ? (SpeciesKind)(int)value : throw new ExperimentException("A detected species is not known.")),
            OptionalText(item, "breedGuess", "breedConfidence"),
            colours,
            Optional(item, "size", "sizeConfidence", value => Enum.IsDefined((AnimalSize)(int)value) ? (AnimalSize)(int)value : throw new ExperimentException("A size is not known.")),
            OptionalText(item, "markings", "markingsConfidence"),
            Optional(item, "collar", "collarConfidence", value => Enum.IsDefined((CollarState)(int)value) ? (CollarState)(int)value : throw new ExperimentException("A collar value is not known.")),
            item.TryGetProperty("collarDescription", out var collarDescription) && collarDescription.ValueKind == JsonValueKind.String ? collarDescription.GetString() : null,
            item.TryGetProperty("description", out var description) && description.ValueKind == JsonValueKind.String ? description.GetString()! : string.Empty,
            [],
            0);

        return new ExportedListing(
            id,
            kind,
            species,
            date,
            Number(item, "lat"),
            Number(item, "lon"),
            Text(item, "authorRef"),
            traits,
            item.TryGetProperty("authorFacts", out var facts) && facts.ValueKind == JsonValueKind.String ? facts.GetString() : null,
            item.TryGetProperty("traitsHash", out var hash) && hash.ValueKind == JsonValueKind.String ? hash.GetString() : null);
    }

    private static TraitValue<T>? Optional<T>(JsonElement item, string valueName, string confidenceName, Func<double, T> convert)
    {
        if (!item.TryGetProperty(valueName, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return new TraitValue<T>(convert(Number(item, valueName)), item.TryGetProperty(confidenceName, out var confidence) && confidence.ValueKind == JsonValueKind.Number ? TraitLimits.ClampConfidence(confidence.GetDouble()) : 0);
    }

    private static TraitValue<string>? OptionalText(JsonElement item, string valueName, string confidenceName)
    {
        if (!item.TryGetProperty(valueName, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return new TraitValue<string>(value.GetString()!, item.TryGetProperty(confidenceName, out var confidence) && confidence.ValueKind == JsonValueKind.Number ? TraitLimits.ClampConfidence(confidence.GetDouble()) : 0);
    }

    private static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!
            : throw new ExperimentException($"\"{name}\" is missing or not text.");

    private static double Number(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number)
            ? number
            : throw new ExperimentException($"\"{name}\" is missing or not a number.");

    private static bool Flag(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : throw new ExperimentException($"\"{name}\" is missing or not true/false.");
}
