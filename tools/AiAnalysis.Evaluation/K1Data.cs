using System.Globalization;
using System.Text;
using System.Text.Json;
using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;

namespace AiAnalysis.Evaluation;

/// <summary>A listing of the K1 data as the calibration sees it: a short label, the kind and the strong traits. Nothing else.</summary>
internal sealed record K1Listing(string Ref, ListingKind Kind, ConflictTraits Traits);

/// <summary>One Lost x Found pair: the cosine similarity (not the distance), the metres between the public points and the days (Found minus Lost).</summary>
internal sealed record K1Pair(string Lost, string Found, double Cosine, int Metres, int Days, bool IsTrue);

/// <summary>
/// The vector-free data of the K1 calibration (FEAT-032, ADR-0042): every Lost x Found pair that passes the hard filters, with the numbers the
/// score needs, plus the strong traits of every listing. It is both what the evaluation computes from a labelled set and what the committed fixture
/// holds, so the tool and the unit test calculate from the same numbers. No id, coordinate, vector or text is part of it.
/// </summary>
/// <param name="Variant">The label of the text variant (<c>v1</c>, <c>v2</c>), for the report.</param>
/// <param name="TextVersion">The <c>EmbeddingText.Version</c> the vectors were made from.</param>
/// <param name="Listings">The listings, in set order.</param>
/// <param name="Pairs">All pairs of the calibration population (the labelled Lost listings against every Found listing), in set order.</param>
/// <param name="Reported">The pair of the live report (not part of <paramref name="Pairs"/>), when the set names one.</param>
internal sealed record K1Data(string Variant, int TextVersion, IReadOnlyList<K1Listing> Listings, IReadOnlyList<K1Pair> Pairs, K1Pair? Reported)
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

    /// <summary>The numbers are rounded this way in both the tool and the fixture, so both give the same figures.</summary>
    internal static double RoundCosine(double cosine) => Math.Round(cosine, 6, MidpointRounding.AwayFromZero);

    /// <summary>Builds the data from a labelled set (needs labels and traits on every listing).</summary>
    public static K1Data From(LabelledSet set, string variant)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentException.ThrowIfNullOrEmpty(variant);

        if (set.Listings.Any(listing => listing.Ref is null || listing.Traits is null))
        {
            throw new LabelledSetException("Every listing needs a \"ref\" and \"traits\" for the K1 calibration.");
        }

        if (set.Listings.Select(listing => listing.Ref).Distinct(StringComparer.Ordinal).Count() != set.Listings.Count)
        {
            throw new LabelledSetException("The \"ref\" labels must be unique.");
        }

        var byId = set.Listings.ToDictionary(listing => listing.Id);
        var labelledLosts = set.Pairs.Select(pair => pair.LostId).ToHashSet();
        var trueKeys = set.Pairs.Select(pair => (pair.LostId, pair.FoundId)).ToHashSet();
        var options = new MatchingOptions();
        var founds = set.Listings.Where(listing => listing.Kind == ListingKind.Found).ToList();

        var pairs = new List<K1Pair>();
        foreach (var lost in set.Listings.Where(listing => listing.Kind == ListingKind.Lost && labelledLosts.Contains(listing.Id)))
        {
            var (from, to) = MatchWindow.For(lost.Kind, lost.OccurredOn, options);
            var query = new MatchQuery(lost.Id, lost.Kind, lost.Species, lost.OccurredOn, lost.Location, Ranking.AuthorBytes(lost.AuthorRef), Ranking.ModelId, lost.Vector, from, to, MatchBound.For(options).RadiusMetres, options.TopK, RankParameters.From(options));
            foreach (var found in founds)
            {
                var candidate = new CandidateListing(found.Id, found.Kind, found.Species, AiListingStatus.Active, found.OccurredOn, found.Location, Ranking.AuthorBytes(found.AuthorRef), Ranking.ModelId);
                if (CandidateFilter.Matches(query, candidate))
                {
                    pairs.Add(PairOf(lost, found, trueKeys.Contains((lost.Id, found.Id))));
                }
            }
        }

        K1Pair? reported = set.Reported is { } named ? PairOf(byId[named.LostId], byId[named.FoundId], false) : null;
        return new K1Data(
            variant,
            set.TextVersion ?? 1,
            [.. set.Listings.Select(listing => new K1Listing(listing.Ref!, listing.Kind, listing.Traits!))],
            pairs,
            reported);
    }

    private static K1Pair PairOf(EvalListing lost, EvalListing found, bool isTrue) => new(
        lost.Ref!,
        found.Ref!,
        RoundCosine(1 - Ranking.CosineDistance(lost.Vector, found.Vector)),
        (int)Math.Round(DistanceBand.Metres(lost.Location, found.Location), MidpointRounding.AwayFromZero),
        found.OccurredOn.DayNumber - lost.OccurredOn.DayNumber,
        isTrue);

    /// <summary>The fixture text: one line per listing and per pair (LF endings, ASCII), so a diff shows what changed.</summary>
    public string ToFixtureJson()
    {
        var text = new StringBuilder();
        text.Append("{\n");
        text.Append(string.Create(CultureInfo.InvariantCulture, $"\"variant\":{JsonSerializer.Serialize(Variant)},\"textVersion\":{TextVersion},\n"));
        text.Append("\"listings\":[\n");
        text.Append(string.Join(",\n", Listings.Select(listing => JsonSerializer.Serialize(ListingDto.From(listing), _json))));
        text.Append("\n],\n\"pairs\":[\n");
        text.Append(string.Join(",\n", Pairs.Select(pair => JsonSerializer.Serialize(PairDto.From(pair), _json))));
        text.Append("\n]");
        if (Reported is { } report)
        {
            text.Append(",\n\"reported\":").Append(JsonSerializer.Serialize(PairDto.From(report), _json));
        }

        text.Append("\n}\n");
        return text.ToString();
    }

    /// <summary>Reads a fixture.</summary>
    /// <exception cref="LabelledSetException">The text is not a valid fixture.</exception>
    public static K1Data FromFixtureJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        FixtureDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<FixtureDto>(json, _json);
        }
        catch (JsonException)
        {
            throw new LabelledSetException("The fixture is not valid.");
        }

        if (dto is null || dto.Listings is null || dto.Pairs is null || string.IsNullOrEmpty(dto.Variant))
        {
            throw new LabelledSetException("The fixture is not valid.");
        }

        return new K1Data(dto.Variant, dto.TextVersion, [.. dto.Listings.Select(listing => listing.ToListing())], [.. dto.Pairs.Select(pair => pair.ToPair())], dto.Reported?.ToPair());
    }

    private sealed record ColourDto(string Value, double Confidence, bool Alternative);

    private sealed record TraitsDto(string? Size, double SizeConfidence, List<ColourDto> Colours);

    private sealed record ListingDto(string Ref, string Kind, TraitsDto Traits)
    {
        public static ListingDto From(K1Listing listing) => new(
            listing.Ref,
            listing.Kind.ToString(),
            new TraitsDto(listing.Traits.Size?.ToString(), listing.Traits.SizeConfidence, [.. listing.Traits.Colours.Select(colour => new ColourDto(colour.Value, colour.Confidence, colour.IsAlternative))]));

        public K1Listing ToListing() => new(
            Ref,
            Enum.Parse<ListingKind>(Kind),
            new ConflictTraits(Traits.Size is null ? null : Enum.Parse<AnimalSize>(Traits.Size), Traits.SizeConfidence, [.. Traits.Colours.Select(colour => new ColourTrait(colour.Value, colour.Confidence, colour.Alternative))]));
    }

    private sealed record PairDto(string Lost, string Found, double Cosine, int Metres, int Days, bool IsTrue)
    {
        public static PairDto From(K1Pair pair) => new(pair.Lost, pair.Found, pair.Cosine, pair.Metres, pair.Days, pair.IsTrue);

        public K1Pair ToPair() => new(Lost, Found, Cosine, Metres, Days, IsTrue);
    }

    private sealed record FixtureDto(string Variant, int TextVersion, List<ListingDto> Listings, List<PairDto> Pairs, PairDto? Reported);
}
