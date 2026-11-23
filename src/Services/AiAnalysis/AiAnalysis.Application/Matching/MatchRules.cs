using AiAnalysis.Domain;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.Application.Matching;

/// <summary>The date window of the candidates (direction-aware, inclusive). Pure.</summary>
public static class MatchWindow
{
    /// <summary>
    /// A Lost listing (dated L) looks for Found listings dated from L minus the "before" days to L plus the "after" days; a Found listing (dated F)
    /// looks for Lost listings dated from F minus the "after" days to F plus the "before" days. The two directions describe the same pairs.
    /// </summary>
    public static (DateOnly From, DateOnly To) For(ListingKind kind, DateOnly occurredOn, MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return kind == ListingKind.Lost
            ? (occurredOn.AddDays(-options.WindowBeforeLostDays), occurredOn.AddDays(options.WindowAfterLostDays))
            : (occurredOn.AddDays(-options.WindowAfterLostDays), occurredOn.AddDays(options.WindowBeforeLostDays));
    }
}

/// <summary>The score of a pair (pure). The components do not depend on which side asked, so the score is symmetric.</summary>
public static class HybridScorer
{
    /// <param name="cosineDistance">The cosine distance of the two vectors (0 identical, 2 opposite).</param>
    /// <param name="distanceMetres">Metres between the public points.</param>
    /// <param name="daysFoundMinusLost">The Found date minus the Lost date in days (negative when found before the loss).</param>
    /// <param name="options">Weights, decays and the similarity range.</param>
    public static ScoreParts Score(double cosineDistance, double distanceMetres, double daysFoundMinusLost, MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var similarity = Math.Clamp((1 - cosineDistance - options.SimilarityFloor) / (options.SimilarityCeiling - options.SimilarityFloor), 0, 1);
        var geo = Math.Exp(-(Math.Max(0, distanceMetres) / 1000) / options.GeoDecayKm);
        var time = daysFoundMinusLost >= 0
            ? Math.Exp(-daysFoundMinusLost / options.LateFoundDecayDays)
            : Math.Exp(-Math.Abs(daysFoundMinusLost) / options.EarlyFoundDecayDays);

        var weights = options.Weights;
        var score = Math.Round((weights.Similarity * similarity) + (weights.Geo * geo) + (weights.Time * time), 3, MidpointRounding.AwayFromZero);
        return new ScoreParts(similarity, geo, time, Math.Clamp(score, 0, 1));
    }
}

/// <summary>The reason codes of a pair and their stored bit mask. The codes are the contract constants.</summary>
public static class ReasonCodes
{
    public const double SimilarThreshold = 0.60;
    public const double VerySimilarThreshold = 0.80;
    public const double NearbyMetres = 5_000;
    public const int CloseDays = 3;

    private static readonly (string Code, int Bit)[] _bits =
    [
        (MatchReasonCodes.SameSpecies, 1),
        (MatchReasonCodes.SimilarAppearance, 2),
        (MatchReasonCodes.VerySimilarAppearance, 4),
        (MatchReasonCodes.Nearby, 8),
        (MatchReasonCodes.CloseInTime, 16),
    ];

    /// <summary>The codes that apply. Species is a hard filter, so <c>SameSpecies</c> is always there; "very similar" replaces "similar".</summary>
    public static IReadOnlyList<string> Of(ScoreParts parts, double distanceMetres, int daysApart)
    {
        ArgumentNullException.ThrowIfNull(parts);

        var codes = new List<string> { MatchReasonCodes.SameSpecies };
        if (parts.Similarity >= VerySimilarThreshold)
        {
            codes.Add(MatchReasonCodes.VerySimilarAppearance);
        }
        else if (parts.Similarity >= SimilarThreshold)
        {
            codes.Add(MatchReasonCodes.SimilarAppearance);
        }

        if (distanceMetres < NearbyMetres)
        {
            codes.Add(MatchReasonCodes.Nearby);
        }

        if (Math.Abs(daysApart) <= CloseDays)
        {
            codes.Add(MatchReasonCodes.CloseInTime);
        }

        return codes;
    }

    /// <summary>The bit mask of the codes (unknown codes are ignored).</summary>
    public static int ToMask(IEnumerable<string> codes)
    {
        ArgumentNullException.ThrowIfNull(codes);

        var set = codes.ToHashSet(StringComparer.Ordinal);
        return _bits.Where(entry => set.Contains(entry.Code)).Aggregate(0, (mask, entry) => mask | entry.Bit);
    }

    /// <summary>The codes of a mask, in the fixed order (never a code outside the contract list).</summary>
    public static IReadOnlyList<string> FromMask(int mask) => [.. _bits.Where(entry => (mask & entry.Bit) != 0).Select(entry => entry.Code)];
}

/// <summary>The distance band of a pair, from the two public points (the contract constants).</summary>
public static class DistanceBand
{
    public static string Of(double metres) => metres switch
    {
        < 1_000 => MatchDistanceBands.Under1Km,
        < 5_000 => MatchDistanceBands.From1To5Km,
        < 20_000 => MatchDistanceBands.From5To20Km,
        _ => MatchDistanceBands.Over20Km,
    };

    /// <summary>The great-circle distance between two public points in metres (haversine, mean earth radius).</summary>
    public static double Metres(GeoPoint a, GeoPoint b)
    {
        const double radius = 6_371_008.8;
        var phiA = a.Latitude * Math.PI / 180;
        var phiB = b.Latitude * Math.PI / 180;
        var dPhi = phiB - phiA;
        var dLambda = (b.Longitude - a.Longitude) * Math.PI / 180;
        var h = Math.Pow(Math.Sin(dPhi / 2), 2) + (Math.Cos(phiA) * Math.Cos(phiB) * Math.Pow(Math.Sin(dLambda / 2), 2));
        return 2 * radius * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }
}

/// <summary>The SQL's hard filters as a C# predicate: the oracle for the SQL text and the filter of the offline evaluation tool.</summary>
public static class CandidateFilter
{
    public static bool Matches(MatchQuery query, CandidateListing candidate)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(candidate);

        return candidate.ListingId != query.ListingId
            && candidate.Kind != query.Kind
            && candidate.Species == query.Species
            && candidate.Status == AiListingStatus.Active
            && !candidate.AuthorRef.AsSpan().SequenceEqual(query.AuthorRef)
            && string.Equals(candidate.ModelId, query.ModelId, StringComparison.Ordinal)
            && candidate.OccurredOn >= query.From
            && candidate.OccurredOn <= query.To
            && DistanceBand.Metres(query.Location, candidate.Location) <= query.RadiusMetres;
    }
}
