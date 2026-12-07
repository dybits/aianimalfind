using AiAnalysis.Domain;

namespace AiAnalysis.Application.Matching;

/// <summary>
/// What the vector query is asked for: the listing, its embedding and the hard filters (computed in C# from the listing and the options so the
/// SQL has only parameters). Never logged.
/// </summary>
/// <param name="ListingId">The listing that is matched (excluded from the answer).</param>
/// <param name="Kind">Lost or Found; the candidates have the other kind.</param>
/// <param name="Species">Candidates have the same species.</param>
/// <param name="OccurredOn">The listing's date.</param>
/// <param name="Location">The listing's public point.</param>
/// <param name="AuthorRef">Candidates have another author.</param>
/// <param name="ModelId">The embedding model; candidates are compared only with vectors of the same model.</param>
/// <param name="Vector">The listing's embedding.</param>
/// <param name="From">The earliest date of a candidate.</param>
/// <param name="To">The latest date of a candidate.</param>
/// <param name="RadiusMetres">The derived technical radius around the public point (<see cref="MatchBound"/>), not a business limit.</param>
/// <param name="Take">At most this many candidates.</param>
/// <param name="Rank">The parameters of the SQL <c>RankScore</c> (computed once from the options).</param>
public sealed record MatchQuery(
    Guid ListingId,
    ListingKind Kind,
    SpeciesKind Species,
    DateOnly OccurredOn,
    GeoPoint Location,
    byte[] AuthorRef,
    string ModelId,
    float[] Vector,
    DateOnly From,
    DateOnly To,
    double RadiusMetres,
    int Take,
    RankParameters Rank)
{
    /// <summary>+1 for a Lost listing, -1 for a Found one: multiplied with (candidate date minus own date) it is always Found minus Lost.</summary>
    public int Direction => Kind == ListingKind.Lost ? 1 : -1;

    /// <summary>The query of an Active listing with an embedding.</summary>
    public static MatchQuery For(AiListing listing, MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(options);

        var embedding = listing.Embedding ?? throw new InvalidOperationException("The listing has no embedding.");
        var (from, to) = MatchWindow.For(listing.ListingType, listing.OccurredOn, options);
        return new MatchQuery(
            listing.ListingId,
            listing.ListingType,
            listing.Species,
            listing.OccurredOn,
            listing.Location,
            listing.AuthorRef,
            embedding.ModelId,
            embedding.Vector,
            from,
            to,
            MatchBound.For(options).RadiusMetres,
            options.TopK,
            RankParameters.From(options));
    }
}

/// <summary>One row of the vector query.</summary>
/// <param name="ListingId">The candidate.</param>
/// <param name="OccurredOn">The candidate's date.</param>
/// <param name="CosineDistance">0 (identical) to 2.</param>
/// <param name="DistanceMetres">Metres between the two public points.</param>
/// <param name="RankScore">The SQL rank (unrounded score) used only for the order; the stored score is always recomputed by <see cref="HybridScorer"/>.</param>
public sealed record MatchCandidateRow(Guid ListingId, DateOnly OccurredOn, double CosineDistance, double DistanceMetres, double RankScore = 0);

/// <summary>A candidate as the C# filter sees it (the SQL's hard filters as a predicate).</summary>
public sealed record CandidateListing(
    Guid ListingId,
    ListingKind Kind,
    SpeciesKind Species,
    AiListingStatus Status,
    DateOnly OccurredOn,
    GeoPoint Location,
    byte[] AuthorRef,
    string ModelId);

/// <summary>The components and the score of one pair. <see cref="Similarity"/> is the unpenalised appearance; <see cref="Score"/> includes the conflict factor.</summary>
public sealed record ScoreParts(double Similarity, double Geo, double Time, double Score, TraitConflict Conflict = default);

/// <summary>
/// The port of the vector query (an exact search after the hard filters). The implementation is one constant, fully parameterised statement;
/// see <c>EfMatchQuery</c>.
/// </summary>
public interface IMatchQuery
{
    Task<IReadOnlyList<MatchCandidateRow>> GetCandidatesAsync(MatchQuery query, CancellationToken cancellationToken);
}
