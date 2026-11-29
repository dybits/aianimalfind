using System.Data;
using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;
using Microsoft.Data.SqlClient;
using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore;

namespace AiAnalysis.Infrastructure.Persistence;

/// <summary>
/// The vector query (architecture 5.2, ADR-0018 as amended, ADR-0034): the hard filters, the derived technical bound and an exact
/// <c>VECTOR_DISTANCE('cosine')</c> search over the candidates, ranked by <c>RankScore</c> (appearance x distance factor x time factor, a copy of
/// <see cref="HybridScorer"/> used for order and <c>TOP</c> only), in one <b>constant</b>, fully parameterised statement. It is raw SQL because the domain keeps the point and the vector as plain
/// values (converters), so <c>VECTOR_DISTANCE</c> and <c>STDistance</c> cannot be written against the entity properties. The text is a
/// compile-time constant without interpolation or concatenation; <c>MatchQuerySqlTests</c> pins it, its parameter tokens and their types, and its
/// agreement with <see cref="CandidateFilter"/>. The query reads only the public point; the exact point never reaches this service. Live
/// verification (values, plan, run time) is the manual check M-17.5.
/// </summary>
internal sealed class EfMatchQuery(AiDbContext db) : IMatchQuery
{
    /// <summary>The reviewed statement (the golden text of <c>MatchQuerySqlTests</c>). Status 1 is <c>AiListingStatus.Active</c>.</summary>
    internal const string Sql = """
        SELECT TOP (@take) c.ListingId, c.OccurredOn, c.CosineDistance, c.DistanceMetres, s.RankScore
        FROM (SELECT l.ListingId, l.OccurredOn,
                     VECTOR_DISTANCE('cosine', e.Vector, @q) AS CosineDistance,
                     l.Location.STDistance(geography::Point(@lat, @lon, 4326)) AS DistanceMetres,
                     @direction * DATEDIFF(day, @date, l.OccurredOn) AS DaysFoundMinusLost
              FROM ai.Listings AS l JOIN ai.ListingEmbeddings AS e ON e.ListingId = l.ListingId
              WHERE l.Status = 1 AND l.ListingType = @oppositeType AND l.Species = @species
                AND l.OccurredOn BETWEEN @from AND @to AND l.ListingId <> @self AND l.AuthorRef <> @authorRef
                AND e.ModelId = @modelId
                AND l.Location.STDistance(geography::Point(@lat, @lon, 4326)) <= @radiusMetres) AS c
        CROSS APPLY (SELECT GREATEST(0e0, LEAST(1e0, (1e0 - c.CosineDistance - @simFloor) / @simRange))
                            * EXP(@geoLnPerMetre * c.DistanceMetres)
                            * EXP(CASE WHEN c.DaysFoundMinusLost >= 0 THEN @lateLnPerDay * c.DaysFoundMinusLost
                                       ELSE @earlyLnPerDay * -c.DaysFoundMinusLost END) AS RankScore) AS s
        WHERE s.RankScore >= @minRankScore
        ORDER BY s.RankScore DESC, c.ListingId
        """;

    public async Task<IReadOnlyList<MatchCandidateRow>> GetCandidatesAsync(MatchQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        // No LINQ composition after the statement: it already orders (best RankScore first) and a composed OrderBy would wrap it in a sub-select.
        return await db.Database
            .SqlQueryRaw<MatchCandidateRow>(Sql, BuildParameters(query))
            .ToListAsync(cancellationToken);
    }

    /// <summary>The parameters of the statement. Every value is typed; nothing is built from text a person wrote.</summary>
    internal static SqlParameter[] BuildParameters(MatchQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        var opposite = query.Kind == ListingKind.Lost ? ListingKind.Found : ListingKind.Lost;
        return
        [
            new SqlParameter("@take", SqlDbType.Int) { Value = query.Take },
            new SqlParameter("@q", Microsoft.Data.SqlDbTypeExtensions.Vector) { Value = new SqlVector<float>(query.Vector) },
            new SqlParameter("@lat", SqlDbType.Float) { Value = query.Location.Latitude },
            new SqlParameter("@lon", SqlDbType.Float) { Value = query.Location.Longitude },
            new SqlParameter("@oppositeType", SqlDbType.TinyInt) { Value = (byte)opposite },
            new SqlParameter("@species", SqlDbType.TinyInt) { Value = (byte)query.Species },
            new SqlParameter("@from", SqlDbType.Date) { Value = query.From.ToDateTime(TimeOnly.MinValue) },
            new SqlParameter("@to", SqlDbType.Date) { Value = query.To.ToDateTime(TimeOnly.MinValue) },
            new SqlParameter("@self", SqlDbType.UniqueIdentifier) { Value = query.ListingId },
            new SqlParameter("@authorRef", SqlDbType.Binary, 32) { Value = query.AuthorRef },
            new SqlParameter("@modelId", SqlDbType.VarChar, 64) { Value = query.ModelId },
            new SqlParameter("@radiusMetres", SqlDbType.Float) { Value = query.RadiusMetres },
            new SqlParameter("@direction", SqlDbType.Int) { Value = query.Direction },
            new SqlParameter("@date", SqlDbType.Date) { Value = query.OccurredOn.ToDateTime(TimeOnly.MinValue) },
            new SqlParameter("@simFloor", SqlDbType.Float) { Value = query.Rank.SimFloor },
            new SqlParameter("@simRange", SqlDbType.Float) { Value = query.Rank.SimRange },
            new SqlParameter("@geoLnPerMetre", SqlDbType.Float) { Value = query.Rank.GeoLnPerMetre },
            new SqlParameter("@lateLnPerDay", SqlDbType.Float) { Value = query.Rank.LateLnPerDay },
            new SqlParameter("@earlyLnPerDay", SqlDbType.Float) { Value = query.Rank.EarlyLnPerDay },
            new SqlParameter("@minRankScore", SqlDbType.Float) { Value = query.Rank.MinRankScore },
        ];
    }
}
