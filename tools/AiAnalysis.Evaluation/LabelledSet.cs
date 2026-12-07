using System.Text.Json;
using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;

namespace AiAnalysis.Evaluation;

/// <summary>One listing of a labelled set: only what matching uses (no title, no contact, no chip, no text).</summary>
/// <param name="Id">The listing id.</param>
/// <param name="Kind">Lost or Found.</param>
/// <param name="Species">The species.</param>
/// <param name="OccurredOn">The date.</param>
/// <param name="Location">The public point.</param>
/// <param name="AuthorRef">Only compared for equality (never the same author on both sides).</param>
/// <param name="Vector">The embedding.</param>
/// <param name="Ref">An optional short label of the listing in reports (<c>P1L</c>), never a name or an id.</param>
/// <param name="Traits">The strong traits of the listing (FEAT-032), or <see langword="null"/> when the set has none.</param>
internal sealed record EvalListing(
    Guid Id,
    ListingKind Kind,
    SpeciesKind Species,
    DateOnly OccurredOn,
    GeoPoint Location,
    string AuthorRef,
    float[] Vector,
    string? Ref = null,
    ConflictTraits? Traits = null);

/// <summary>A pair the person who labelled the set knows belongs together.</summary>
internal sealed record EvalPair(Guid LostId, Guid FoundId);

/// <summary>The input or the contents of a set is not valid. The message names the problem, never a value from the file.</summary>
internal sealed class LabelledSetException(string message) : Exception(message);

/// <summary>
/// A labelled set: listings with their vectors and the true Lost/Found pairs. The loader is strict: every pair id exists, the pair is Lost then Found,
/// all vectors have the same length, numbers are finite, and a member that looks like personal data (e-mail, phone, name, chip) or any unknown
/// member is refused, so a real export cannot leak into a report by accident.
/// </summary>
internal sealed class LabelledSet
{
    private static readonly string[] _listingMembers = ["id", "type", "species", "occurredOn", "lat", "lon", "authorRef", "vector"];
    private static readonly string[] _optionalListingMembers = ["ref", "traits"];
    private static readonly string[] _traitMembers = ["size", "sizeConfidence", "colours"];
    private static readonly string[] _colourMembers = ["value", "confidence"];
    private static readonly string[] _optionalColourMembers = ["alternative"];
    private static readonly string[] _pairMembers = ["lostId", "foundId"];
    private static readonly string[] _personalWords = ["email", "mail", "phone", "name", "chip", "address", "contact", "title", "description"];

    public LabelledSet(IReadOnlyList<EvalListing> listings, IReadOnlyList<EvalPair> pairs, EvalPair? reported = null, int? textVersion = null)
    {
        Listings = listings;
        Pairs = pairs;
        Reported = reported;
        TextVersion = textVersion;
    }

    /// <summary>The pair of the live report (a Lost listing and the Found listing it was wrongly matched with); it is not a labelled pair and not part of the populations.</summary>
    public EvalPair? Reported { get; }

    /// <summary>The version of the embedding text the vectors were made from (<c>EmbeddingText.Version</c>), when the set says so.</summary>
    public int? TextVersion { get; }

    public IReadOnlyList<EvalListing> Listings { get; }

    public IReadOnlyList<EvalPair> Pairs { get; }

    /// <summary>Parses and validates a set.</summary>
    /// <exception cref="LabelledSetException">The text is not a valid set.</exception>
    public static LabelledSet Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new LabelledSetException("The set is not valid JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new LabelledSetException("The set must be a JSON object with \"listings\" and \"pairs\".");
            }

            RequireMembers(root, ["listings", "pairs"], "the set", ["reported", "textVersion"]);
            var listings = ReadListings(root.GetProperty("listings"));
            var pairs = ReadPairs(root.GetProperty("pairs"), listings);
            EvalPair? reported = null;
            if (root.TryGetProperty("reported", out var reportedElement))
            {
                reported = ReadPairs(JsonSerializer.SerializeToElement(new[] { reportedElement }), listings)[0];
            }

            int? textVersion = null;
            if (root.TryGetProperty("textVersion", out var versionElement))
            {
                textVersion = versionElement.ValueKind == JsonValueKind.Number && versionElement.TryGetInt32(out var version) && version > 0
                    ? version
                    : throw new LabelledSetException("\"textVersion\" must be a positive whole number.");
            }

            return new LabelledSet(listings, pairs, reported, textVersion);
        }
    }

    /// <summary>Reads and validates a file.</summary>
    public static LabelledSet Load(string path)
    {
        try
        {
            return Parse(File.ReadAllText(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new LabelledSetException("The set file could not be read.");
        }
    }

    private static List<EvalListing> ReadListings(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() == 0)
        {
            throw new LabelledSetException("\"listings\" must be a non-empty array.");
        }

        var result = new List<EvalListing>();
        var ids = new HashSet<Guid>();
        int? length = null;
        foreach (var item in element.EnumerateArray())
        {
            RequireMembers(item, _listingMembers, "a listing", _optionalListingMembers);
            var id = ReadGuid(item, "id");
            if (!ids.Add(id))
            {
                throw new LabelledSetException("A listing id appears twice.");
            }

            var kind = ReadEnum<ListingKind>(item, "type");
            var species = ReadEnum<SpeciesKind>(item, "species");
            var occurredOn = DateOnly.TryParseExact(ReadString(item, "occurredOn"), "yyyy-MM-dd", out var date)
                ? date
                : throw new LabelledSetException("\"occurredOn\" must be yyyy-MM-dd.");
            var lat = ReadNumber(item, "lat");
            var lon = ReadNumber(item, "lon");
            if (lat is < -90 or > 90 || lon is < -180 or > 180)
            {
                throw new LabelledSetException("A coordinate is out of range.");
            }

            var vector = ReadVector(item.GetProperty("vector"));
            if ((length ??= vector.Length) != vector.Length)
            {
                throw new LabelledSetException("All vectors must have the same length.");
            }

            var label = item.TryGetProperty("ref", out _) ? ReadLabel(item) : null;
            var traits = item.TryGetProperty("traits", out var traitsElement) ? ReadTraits(traitsElement) : null;
            result.Add(new EvalListing(id, kind, species, occurredOn, new GeoPoint(lat, lon), ReadString(item, "authorRef"), vector, label, traits));
        }

        return result;
    }

    private static List<EvalPair> ReadPairs(JsonElement element, List<EvalListing> listings)
    {
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() == 0)
        {
            throw new LabelledSetException("\"pairs\" must be a non-empty array.");
        }

        var byId = listings.ToDictionary(listing => listing.Id);
        var result = new List<EvalPair>();
        foreach (var item in element.EnumerateArray())
        {
            RequireMembers(item, _pairMembers, "a pair");
            var lost = ReadGuid(item, "lostId");
            var found = ReadGuid(item, "foundId");
            if (!byId.TryGetValue(lost, out var lostListing) || !byId.TryGetValue(found, out var foundListing))
            {
                throw new LabelledSetException("A pair names a listing that does not exist.");
            }

            if (lostListing.Kind != ListingKind.Lost || foundListing.Kind != ListingKind.Found)
            {
                throw new LabelledSetException("A pair must be a Lost listing and a Found listing.");
            }

            result.Add(new EvalPair(lost, found));
        }

        return result;
    }

    private static string ReadLabel(JsonElement item)
    {
        var label = ReadString(item, "ref");
        return label.Length <= 12 && label.All(char.IsAsciiLetterOrDigit) ? label : throw new LabelledSetException("\"ref\" must be at most 12 letters or digits.");
    }

    private static ConflictTraits ReadTraits(JsonElement element)
    {
        RequireMembers(element, [], "traits", _traitMembers);
        AnimalSize? size = null;
        var sizeConfidence = 0.0;
        if (element.TryGetProperty("size", out var sizeElement) && sizeElement.ValueKind != JsonValueKind.Null)
        {
            size = ReadEnum<AnimalSize>(element, "size");
            sizeConfidence = ReadConfidence(element, "sizeConfidence");
        }

        var colours = new List<ColourTrait>();
        if (element.TryGetProperty("colours", out var coloursElement))
        {
            if (coloursElement.ValueKind != JsonValueKind.Array || coloursElement.GetArrayLength() > TraitLimits.MaxColours + 5)
            {
                throw new LabelledSetException("\"colours\" must be a short array.");
            }

            foreach (var colour in coloursElement.EnumerateArray())
            {
                RequireMembers(colour, _colourMembers, "a colour", _optionalColourMembers);
                var value = ReadString(colour, "value");
                if (value.Length > TraitLimits.MaxColourLength)
                {
                    throw new LabelledSetException("A colour is too long.");
                }

                var alternative = false;
                if (colour.TryGetProperty("alternative", out var altElement))
                {
                    alternative = altElement.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        _ => throw new LabelledSetException("\"alternative\" must be true or false."),
                    };
                }

                colours.Add(new ColourTrait(value, ReadConfidence(colour, "confidence"), alternative));
            }
        }

        return new ConflictTraits(size, sizeConfidence, colours);
    }

    private static double ReadConfidence(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out _))
        {
            throw new LabelledSetException($"\"{name}\" is missing.");
        }

        var value = ReadNumber(item, name);
        return value is >= 0 and <= 1 ? value : throw new LabelledSetException($"\"{name}\" must be from 0 to 1.");
    }

    private static void RequireMembers(JsonElement element, string[] allowed, string what, string[]? optional = null)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new LabelledSetException($"Expected an object for {what}.");
        }

        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (_personalWords.Any(word => property.Name.Contains(word, StringComparison.OrdinalIgnoreCase)))
            {
                throw new LabelledSetException($"{what} has a member that looks like personal data; a set holds ids, vectors, places and dates only.");
            }

            if (!allowed.Contains(property.Name, StringComparer.Ordinal) && optional?.Contains(property.Name, StringComparer.Ordinal) != true)
            {
                throw new LabelledSetException($"{what} has an unknown member.");
            }

            present.Add(property.Name);
        }

        if (allowed.Any(name => !present.Contains(name)))
        {
            throw new LabelledSetException($"{what} is missing a member.");
        }
    }

    private static Guid ReadGuid(JsonElement item, string name) =>
        Guid.TryParse(ReadString(item, name), out var id) ? id : throw new LabelledSetException($"\"{name}\" must be a GUID.");

    private static string ReadString(JsonElement item, string name)
    {
        var element = item.GetProperty(name);
        return element.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(element.GetString())
            ? element.GetString()!
            : throw new LabelledSetException($"\"{name}\" must be a non-empty string.");
    }

    private static TEnum ReadEnum<TEnum>(JsonElement item, string name)
        where TEnum : struct, Enum =>
        Enum.TryParse<TEnum>(ReadString(item, name), ignoreCase: false, out var value) && Enum.IsDefined(value)
            ? value
            : throw new LabelledSetException($"\"{name}\" has an unknown value.");

    private static double ReadNumber(JsonElement item, string name)
    {
        var element = item.GetProperty(name);
        return element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var value) && double.IsFinite(value)
            ? value
            : throw new LabelledSetException($"\"{name}\" must be a finite number.");
    }

    private static float[] ReadVector(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() == 0)
        {
            throw new LabelledSetException("\"vector\" must be a non-empty array of numbers.");
        }

        var values = new float[element.GetArrayLength()];
        var index = 0;
        foreach (var number in element.EnumerateArray())
        {
            if (number.ValueKind != JsonValueKind.Number || !number.TryGetSingle(out var value) || !float.IsFinite(value))
            {
                throw new LabelledSetException("\"vector\" must hold finite numbers only.");
            }

            values[index++] = value;
        }

        return values;
    }
}
