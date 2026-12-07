using System.Data;
using System.Text.RegularExpressions;
using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;
using AiAnalysis.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.Data.SqlTypes;

namespace AiAnalysis.UnitTests.Infrastructure;

/// <summary>
/// FEAT-017 T24: the vector SQL is a constant; its text, its parameters and their agreement with the C# filter are pinned here. The SQL itself
/// (values, plan, run time) runs only in the manual session M-17.5.
/// </summary>
public sealed partial class MatchQuerySqlTests
{
    private const string Golden = """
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

    private static readonly string[] _expectedParameters =
    [
        "@take", "@q", "@lat", "@lon", "@oppositeType", "@species", "@from", "@to", "@self", "@authorRef", "@modelId", "@radiusMetres",
        "@direction", "@date", "@simFloor", "@simRange", "@geoLnPerMetre", "@lateLnPerDay", "@earlyLnPerDay", "@minRankScore",
    ];

    private static readonly MatchingOptions _options = new();

    [GeneratedRegex(@"@\w+")]
    private static partial Regex Token();

    private static MatchQuery Query(ListingKind kind = ListingKind.Lost, SpeciesKind species = SpeciesKind.Cat)
    {
        var listing = AiListing.Create(Guid.NewGuid());
        listing.ApplyState(1, AiListingStatus.Active, DateTimeOffset.UnixEpoch, kind, species, new DateOnly(2026, 5, 1), new GeoPoint(54.7, 25.3), new byte[32]);
        listing.SetEmbedding("embedding-model-x", new float[ListingEmbedding.Dimensions], new byte[32], DateTimeOffset.UnixEpoch);
        return MatchQuery.For(listing, _options);
    }

    private static string Normalised(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public void Sql_IsExactlyTheReviewedStatement() => Normalised(EfMatchQuery.Sql).ShouldBe(Normalised(Golden));

    [Fact]
    [Trait("AC", "FEAT-022/US-1/S1")]
    public void Sql_RanksByTheScore_NotByCosineDistance()
    {
        var sql = Normalised(EfMatchQuery.Sql);

        sql.ShouldContain("ORDER BY s.RankScore DESC, c.ListingId");
        sql.ShouldNotContain("ORDER BY CosineDistance");
        sql.ShouldContain("WHERE s.RankScore >= @minRankScore");
    }

    [Fact]
    [Trait("AC", "FEAT-017/NFR-Security")]
    public void Sql_HasNoInterpolationOrConcatenation()
    {
        var field = typeof(EfMatchQuery).GetField("Sql", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).ShouldNotBeNull();

        field.IsLiteral.ShouldBeTrue("Sql must be a compile-time constant");
        foreach (var forbidden in new[] { "{", "}", "$", "\"", "+", ";", "--" })
        {
            EfMatchQuery.Sql.ShouldNotContain(forbidden);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-017/NFR-Security")]
    public void Sql_ParameterTokens_EqualTheBuiltParameters()
    {
        var tokens = Token().Matches(EfMatchQuery.Sql).Select(m => m.Value).Distinct().ToList();
        var built = EfMatchQuery.BuildParameters(Query()).Select(p => p.ParameterName).ToList();

        tokens.ShouldBe(_expectedParameters, ignoreOrder: true);
        built.ShouldBe(_expectedParameters, ignoreOrder: true);
        built.Distinct().Count().ShouldBe(built.Count);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public void Sql_ContainsTheRequiredTokens_AndNothingPersonal()
    {
        foreach (var token in new[]
        {
            "TOP (@take)", "VECTOR_DISTANCE('cosine'", "STDistance", "geography::Point(@lat, @lon, 4326)", "ai.Listings", "ai.ListingEmbeddings",
            "l.Status = 1", "ORDER BY s.RankScore DESC", "AuthorRef <> @authorRef", "ModelId = @modelId", "ListingId <> @self",
        })
        {
            Normalised(EfMatchQuery.Sql).ShouldContain(token);
        }

        foreach (var token in new[] { "ChipNumber", "Title", "OPTION", "SELECT *", "ExactLocation", "Description", "Author" + "Text" })
        {
            EfMatchQuery.Sql.ShouldNotContain(token, Case.Insensitive);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-017/NFR-Security")]
    public void Parameters_Types_AreAsReviewed()
    {
        var parameters = EfMatchQuery.BuildParameters(Query()).ToDictionary(p => p.ParameterName);

        parameters["@q"].SqlDbType.ShouldBe(Microsoft.Data.SqlDbTypeExtensions.Vector);
        parameters["@q"].Value.ShouldBeOfType<SqlVector<float>>().Length.ShouldBe(1536);
        parameters["@authorRef"].SqlDbType.ShouldBe(SqlDbType.Binary);
        parameters["@authorRef"].Size.ShouldBe(32);
        parameters["@modelId"].SqlDbType.ShouldBe(SqlDbType.VarChar);
        parameters["@modelId"].Size.ShouldBe(64);
        parameters["@take"].SqlDbType.ShouldBe(SqlDbType.Int);
        parameters["@lat"].SqlDbType.ShouldBe(SqlDbType.Float);
        parameters["@lon"].SqlDbType.ShouldBe(SqlDbType.Float);
        parameters["@radiusMetres"].SqlDbType.ShouldBe(SqlDbType.Float);
        parameters["@oppositeType"].SqlDbType.ShouldBe(SqlDbType.TinyInt);
        parameters["@species"].SqlDbType.ShouldBe(SqlDbType.TinyInt);
        parameters["@from"].SqlDbType.ShouldBe(SqlDbType.Date);
        parameters["@to"].SqlDbType.ShouldBe(SqlDbType.Date);
        parameters["@self"].SqlDbType.ShouldBe(SqlDbType.UniqueIdentifier);
        parameters["@direction"].SqlDbType.ShouldBe(SqlDbType.Int);
        parameters["@date"].SqlDbType.ShouldBe(SqlDbType.Date);
        foreach (var name in new[] { "@simFloor", "@simRange", "@geoLnPerMetre", "@lateLnPerDay", "@earlyLnPerDay", "@minRankScore" })
        {
            parameters[name].SqlDbType.ShouldBe(SqlDbType.Float, name);
        }

        parameters.Values.Where(p => p.Value is string).Select(p => p.ParameterName).ShouldBe(["@modelId"]);
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-8/S2")]
    [InlineData(ListingKind.Lost)]
    [InlineData(ListingKind.Found)]
    public void Parameters_AgreeWithTheCSharpFilter(ListingKind kind)
    {
        var query = Query(kind, SpeciesKind.Dog);
        var parameters = EfMatchQuery.BuildParameters(query).ToDictionary(p => p.ParameterName, p => p.Value);
        var (from, to) = MatchWindow.For(kind, new DateOnly(2026, 5, 1), _options);

        parameters["@from"].ShouldBe(from.ToDateTime(TimeOnly.MinValue));
        parameters["@to"].ShouldBe(to.ToDateTime(TimeOnly.MinValue));
        var rank = RankParameters.From(_options);
        parameters["@radiusMetres"].ShouldBe(MatchBound.For(_options).RadiusMetres);
        parameters["@radiusMetres"].ShouldBe(541_000d);
        parameters["@direction"].ShouldBe(kind == ListingKind.Lost ? 1 : -1);
        parameters["@date"].ShouldBe(new DateOnly(2026, 5, 1).ToDateTime(TimeOnly.MinValue));
        parameters["@simFloor"].ShouldBe(rank.SimFloor);
        parameters["@simRange"].ShouldBe(rank.SimRange);
        parameters["@geoLnPerMetre"].ShouldBe(rank.GeoLnPerMetre);
        parameters["@lateLnPerDay"].ShouldBe(rank.LateLnPerDay);
        parameters["@earlyLnPerDay"].ShouldBe(rank.EarlyLnPerDay);
        parameters["@minRankScore"].ShouldBe(rank.MinRankScore);
        parameters["@take"].ShouldBe(_options.TopK);
        parameters["@oppositeType"].ShouldBe((byte)(kind == ListingKind.Lost ? ListingKind.Found : ListingKind.Lost));
        parameters["@species"].ShouldBe((byte)SpeciesKind.Dog);
        parameters["@lat"].ShouldBe(54.7);
        parameters["@lon"].ShouldBe(25.3);
        EfMatchQuery.Sql.ShouldContain($"l.Status = {(int)AiListingStatus.Active} ");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public void Query_NeverBuiltFromAnEmbeddingOfAnotherModel()
    {
        var parameters = EfMatchQuery.BuildParameters(Query()).ToDictionary(p => p.ParameterName, p => p.Value);

        parameters["@modelId"].ShouldBe("embedding-model-x");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public void Query_OfAListingWithoutEmbedding_IsRefused()
    {
        var listing = AiListing.Create(Guid.NewGuid());
        listing.ApplyState(1, AiListingStatus.Active, DateTimeOffset.UnixEpoch, ListingKind.Lost, SpeciesKind.Cat, new DateOnly(2026, 5, 1), new GeoPoint(54, 25), new byte[32]);

        Should.Throw<InvalidOperationException>(() => MatchQuery.For(listing, _options));
    }

    [Theory]
    [Trait("AC", "FEAT-022/US-4/S1")]
    [InlineData(ListingKind.Lost, 1, -31, 580)]
    [InlineData(ListingKind.Found, -1, -580, 31)]
    public void MatchQuery_CarriesTheDerivedBoundAndDirection(ListingKind kind, int direction, int fromDays, int toDays)
    {
        var query = Query(kind);
        var date = new DateOnly(2026, 5, 1);

        query.Direction.ShouldBe(direction);
        query.From.ShouldBe(date.AddDays(fromDays));
        query.To.ShouldBe(date.AddDays(toDays));
        query.RadiusMetres.ShouldBe(541_000d);
        query.Take.ShouldBe(100);
        query.Rank.ShouldBe(RankParameters.From(_options));
    }
}
