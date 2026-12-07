using System.Security.Cryptography;
using System.Text;
using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;

namespace AiAnalysis.Evaluation;

/// <summary>
/// Ranks the candidates of every Lost listing of a labelled set with the code of the service: the filters (<see cref="CandidateFilter"/>: business rules, the derived search bound and the score floor), the
/// cosine distance computed here instead of by <c>VECTOR_DISTANCE</c>, and <see cref="HybridScorer"/>. The rank of the true Found listing is what
/// the metrics use; a true counterpart the filters remove has no rank (it counts as "never found").
/// </summary>
internal static class Ranking
{
    public const string ModelId = "evaluation";

    /// <summary>The 1-based rank of the true counterpart of each pair, or <see langword="null"/> when the filters removed it.</summary>
    public static IReadOnlyList<int?> Rank(LabelledSet set, Variant variant)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(variant);

        var byId = set.Listings.ToDictionary(listing => listing.Id);
        var founds = set.Listings.Where(listing => listing.Kind == ListingKind.Found).ToList();
        var ranks = new List<int?>(set.Pairs.Count);
        foreach (var pair in set.Pairs)
        {
            var lost = byId[pair.LostId];
            ranks.Add(RankOf(lost, pair.FoundId, founds, variant.Options));
        }

        return ranks;
    }

    /// <summary>The ordered candidate list of one Lost listing (best first).</summary>
    public static IReadOnlyList<(Guid ListingId, double Score)> Candidates(EvalListing lost, IReadOnlyList<EvalListing> founds, MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(lost);
        ArgumentNullException.ThrowIfNull(founds);
        ArgumentNullException.ThrowIfNull(options);

        var (from, to) = MatchWindow.For(lost.Kind, lost.OccurredOn, options);
        var query = new MatchQuery(lost.Id, lost.Kind, lost.Species, lost.OccurredOn, lost.Location, AuthorBytes(lost.AuthorRef), ModelId, lost.Vector, from, to, MatchBound.For(options).RadiusMetres, options.TopK, RankParameters.From(options));

        var scored = new List<(Guid ListingId, double Score)>();
        foreach (var found in founds)
        {
            var candidate = new CandidateListing(found.Id, found.Kind, found.Species, AiListingStatus.Active, found.OccurredOn, found.Location, AuthorBytes(found.AuthorRef), ModelId);
            var cosine = CosineDistance(lost.Vector, found.Vector);
            if (!CandidateFilter.Matches(query, candidate, cosine))
            {
                continue;
            }

            var metres = DistanceBand.Metres(lost.Location, found.Location);
            var days = found.OccurredOn.DayNumber - lost.OccurredOn.DayNumber;
            var parts = HybridScorer.Score(cosine, metres, days, options);
            scored.Add((found.Id, parts.Score));
        }

        return [.. scored.OrderByDescending(entry => entry.Score).ThenBy(entry => entry.ListingId)];
    }

    /// <summary>The cosine distance (0 identical, 2 opposite) as <c>VECTOR_DISTANCE('cosine')</c> defines it.</summary>
    public static double CosineDistance(float[] a, float[] b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        double dot = 0;
        double normA = 0;
        double normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += (double)a[i] * b[i];
            normA += (double)a[i] * a[i];
            normB += (double)b[i] * b[i];
        }

        return normA == 0 || normB == 0 ? 1 : 1 - (dot / (Math.Sqrt(normA) * Math.Sqrt(normB)));
    }

    private static int? RankOf(EvalListing lost, Guid trueFound, IReadOnlyList<EvalListing> founds, MatchingOptions options)
    {
        var ordered = Candidates(lost, founds, options);
        for (var index = 0; index < ordered.Count; index++)
        {
            if (ordered[index].ListingId == trueFound)
            {
                return index + 1;
            }
        }

        return null;
    }

    internal static byte[] AuthorBytes(string authorRef) => SHA256.HashData(Encoding.UTF8.GetBytes(authorRef));
}
