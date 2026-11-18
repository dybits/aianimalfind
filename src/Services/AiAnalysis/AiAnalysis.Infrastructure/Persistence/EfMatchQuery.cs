using System.Data;
using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;
using Microsoft.Data.SqlClient;
using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore;

namespace AiAnalysis.Infrastructure.Persistence;

/// <summary>
/// The vector query (architecture 5.2, ADR-0018 as amended): the hard filters and an exact <c>VECTOR_DISTANCE('cosine')</c> search over the
/// candidates, in one <b>constant</b>, fully parameterised statement. It is raw SQL because the domain keeps the point and the vector as plain
/// values (converters), so <c>VECTOR_DISTANCE</c> and <c>STDistance</c> cannot be written against the entity properties. The text is a
/// compile-time constant without interpolation or concatenation; <c>MatchQuerySqlTests</c> pins it, its parameter tokens and their types, and its
/// agreement with <see cref="CandidateFilter"/>. The query reads only the public point; the exact point never reaches this service. Live
/// verification (values, plan, run time) is the manual check M-17.5.
/// </summary>
internal sealed class EfMatchQuery(AiDbContext db) : IMatchQuery
{
    /// <summary>The reviewed statement (the golden text of <c>MatchQuerySqlTests</c>). Status 1 is <c>AiListingStatus.Active</c>.</summary>
    internal const string Sql = "SELECT TOP (@take) l.ListingId, l.OccurredOn, VECTOR_DISTANCE('cosine', e.Vector, @q) AS CosineDistance, l.Location.STDistance(geography::Point(@lat, @lon, 4326)) AS DistanceMetres FROM ai.Listings AS l JOIN ai.ListingEmbeddings AS e ON e.ListingId = l.ListingId WHERE l.Status = 1 AND l.ListingType = @oppositeType AND l.Species = @species AND l.OccurredOn BETWEEN @from AND @to AND l.ListingId <> @self AND l.AuthorRef <> @authorRef AND e.ModelId = @modelId AND l.Location.STDistance(geography::Point(@lat, @lon, 4326)) <= @radiusMetres ORDER BY CosineDistance";

    public async Task<IReadOnlyList<MatchCandidateRow>> GetCandidatesAsync(MatchQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        return await db.Database
            .SqlQueryRaw<MatchCandidateRow>(Sql, BuildParameters(query))
            .OrderBy(row => row.CosineDistance)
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
        ];
    }
}
