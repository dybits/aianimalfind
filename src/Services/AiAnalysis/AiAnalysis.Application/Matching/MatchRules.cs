using AiAnalysis.Domain;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.Application.Matching;

/// <summary>The date window of the candidates (direction-aware, inclusive), derived from the score settings by <see cref="MatchBound"/>. Pure.</summary>
public static class MatchWindow
{
    /// <summary>
    /// A Lost listing (dated L) looks for Found listings dated from L minus the "before" days to L plus the "after" days; a Found listing (dated F)
    /// looks for Lost listings dated from F minus the "after" days to F plus the "before" days. The two directions describe the same pairs.
    /// </summary>
    public static (DateOnly From, DateOnly To) For(ListingKind kind, DateOnly occurredOn, MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var (_, after, before) = MatchBound.For(options);
        return kind == ListingKind.Lost
            ? (occurredOn.AddDays(-before), occurredOn.AddDays(after))
            : (occurredOn.AddDays(-after), occurredOn.AddDays(before));
    }
}

/// <summary>
/// The score of a pair (pure, ADR-0034, ADR-0042): <c>appearance x G x T x C</c>. The factors do not depend on which side asked, so the score is symmetric.
/// <c>C = ColourConflictFactor^colourConflict x SizeConflictFactor^sizeConflict</c> (1 without a trait conflict).
/// <c>G = (1 - DistanceLossPerStep)^(km / DistanceStepKm)</c>; <c>T = (1 - LateLossPerStep)^(days / LateStepDays)</c> when the Found date is not
/// before the Lost date, else <c>0.5^(|days| / EarlyHalfLifeDays)</c>. This is the only authority for the stored score.
/// </summary>
public static class HybridScorer
{
    /// <param name="cosineDistance">The cosine distance of the two vectors (0 identical, 2 opposite).</param>
    /// <param name="distanceMetres">Metres between the public points.</param>
    /// <param name="daysFoundMinusLost">The Found date minus the Lost date in days (negative when found before the loss).</param>
    /// <param name="options">The decay settings, the similarity range and the conflict factors.</param>
    /// <param name="conflict">The trait conflicts of the pair (none by default).</param>
    public static ScoreParts Score(double cosineDistance, double distanceMetres, double daysFoundMinusLost, MatchingOptions options, TraitConflict conflict = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        var appearance = Math.Clamp((1 - cosineDistance - options.SimilarityFloor) / (options.SimilarityCeiling - options.SimilarityFloor), 0, 1);
        var geo = Math.Pow(1 - options.DistanceLossPerStep, Math.Max(0, distanceMetres) / 1000 / options.DistanceStepKm);
        var time = daysFoundMinusLost >= 0
            ? Math.Pow(1 - options.LateLossPerStep, daysFoundMinusLost / options.LateStepDays)
            : Math.Pow(0.5, -daysFoundMinusLost / options.EarlyHalfLifeDays);

        var factor = ConflictFactor(conflict, options);
        var score = Math.Round(appearance * geo * time * factor, 3, MidpointRounding.AwayFromZero);
        return new ScoreParts(appearance, geo, time, Math.Clamp(score, 0, 1), conflict);
    }

    /// <summary>The conflict factor <c>C</c>: 1 without a conflict, otherwise the product of the factors of the conflicting traits.</summary>
    public static double ConflictFactor(TraitConflict conflict, MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return (conflict.Colour ? options.ColourConflictFactor : 1) * (conflict.Size ? options.SizeConflictFactor : 1);
    }

    /// <summary>Whether a rounded score is stored: from <see cref="MatchingOptions.StoredMinScore"/> (0.050 yes, 0.049 no).</summary>
    public static bool IsStored(double score, MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return score >= options.StoredMinScore;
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
        (MatchReasonCodes.DifferentColour, 32),
        (MatchReasonCodes.DifferentSize, 64),
    ];

    /// <summary>
    /// The codes that apply. Species is a hard filter, so <c>SameSpecies</c> is always there; "very similar" replaces "similar". A pair with a trait
    /// conflict never carries a similar-appearance code and gets <c>DifferentColour</c> and/or <c>DifferentSize</c> instead (FEAT-032).
    /// </summary>
    public static IReadOnlyList<string> Of(ScoreParts parts, double distanceMetres, int daysApart)
    {
        ArgumentNullException.ThrowIfNull(parts);

        var codes = new List<string> { MatchReasonCodes.SameSpecies };
        if (parts.Conflict.Any)
        {
            // No "similar" code for a pair the AI is confident differs in a strong trait.
        }
        else if (parts.Similarity >= VerySimilarThreshold)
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

        if (parts.Conflict.Colour)
        {
            codes.Add(MatchReasonCodes.DifferentColour);
        }

        if (parts.Conflict.Size)
        {
            codes.Add(MatchReasonCodes.DifferentSize);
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

/// <summary>
/// The SQL's filters as a C# predicate: the oracle for the SQL text and the filter of the offline evaluation tool. Species, type, status, author
/// and model are business rules; the radius and the date window are the derived technical bound (<see cref="MatchBound"/>); the rank floor is the
/// score minimum.
/// </summary>
public static class CandidateFilter
{
    /// <summary>The filters plus the rank floor: the candidate's score must reach <see cref="RankParameters.MinRankScore"/>.</summary>
    public static bool Matches(MatchQuery query, CandidateListing candidate, double cosineDistance)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(candidate);

        if (!Matches(query, candidate))
        {
            return false;
        }

        var metres = DistanceBand.Metres(query.Location, candidate.Location);
        var days = (query.Kind == ListingKind.Lost ? candidate.OccurredOn.DayNumber - query.OccurredOn.DayNumber : query.OccurredOn.DayNumber - candidate.OccurredOn.DayNumber);
        return query.Rank.RankScore(cosineDistance, metres, days) >= query.Rank.MinRankScore;
    }

    /// <summary>The filters without the score: business rules and the derived bound.</summary>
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
