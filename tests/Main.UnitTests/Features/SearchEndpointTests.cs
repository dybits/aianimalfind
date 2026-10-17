using System.Text.Json;
using Main.Api.Features.Listings;
using Main.Api.Hosting;
using Main.Application.Listings.Search;
using Main.Application.Observability;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>GET /api/listings called as a method: raw query values to the typed query, codes for bad values, the public response shape.</summary>
public sealed class SearchEndpointTests : IDisposable
{
    private readonly Mock<IListingSearch> _search = new(MockBehavior.Strict);
    private readonly TestMeterFactory _meters = new();

    public void Dispose() => _meters.Dispose();

    private SearchListingsHandler Handler() =>
        new(new SearchListingsValidator(), _search.Object, new MainMetrics(_meters), new FakeTimeProvider());

    private Task<IResult> Call(
        string? type = null, string? species = null, string? from = null, string? to = null, string? q = null,
        string? lat = null, string? lon = null, string? radiusKm = null, string? sort = null, string? page = null, string? pageSize = null) =>
        SearchListingsEndpoint.HandleAsync(Handler(), TestContext.Current.CancellationToken, type, species, from, to, q, lat, lon, radiusKm, sort, page, pageSize);

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private SearchListingsQuery? _captured;

    private void SetupSearch(params ListingSummaryRow[] rows) =>
        _search.Setup(s => s.SearchAsync(It.IsAny<SearchListingsQuery>(), It.IsAny<CancellationToken>()))
            .Callback<SearchListingsQuery, CancellationToken>((query, _) => _captured = query)
            .ReturnsAsync(new ListingSearchPage(rows, rows.Length));

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public async Task NoParameters_NewestFirstPageOneSizeTwenty()
    {
        SetupSearch();

        var result = await Call();

        result.ShouldBeOfType<Ok<ListingPageResponse>>().Value!.Items.ShouldBeEmpty();
        _captured.ShouldBe(new SearchListingsQuery());
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S2")]
    [Trait("AC", "FEAT-005/US-4/S3")]
    public async Task AllParameters_AreReadInvariantAndCaseInsensitive()
    {
        SetupSearch();

        await Call("found", "CAT", "2026-10-01", "2026-10-08", "grey collar", "54.7233", "25.3327", "5.5", "Distance", "2", "10");

        _captured.ShouldBe(new SearchListingsQuery(
            ListingType.Found, Species.Cat, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 8), "grey collar", 54.7233, 25.3327, 5.5, SearchSort.Distance, 2, 10));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public async Task EmptyValues_CountAsAbsent_LikeAnHtmlFormThatSendsEmptyFields()
    {
        SetupSearch();

        await Call("", "", "", "", "", "", "", "", "", "", "");

        _captured.ShouldBe(new SearchListingsQuery());
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S6")]
    [InlineData("type", "Cat", "type.invalid")]
    [InlineData("type", "2", "type.invalid")]
    [InlineData("species", "Unicorn", "species.invalid")]
    [InlineData("species", "99", "species.invalid")]
    [InlineData("sort", "price", "sort.invalid")]
    [InlineData("from", "10/01/2026", "from.invalid")]
    [InlineData("to", "2026-13-40", "to.invalid")]
    [InlineData("lat", "abc", "lat.invalid")]
    [InlineData("lon", "NaN", "lon.invalid")]
    [InlineData("radiusKm", "1e999", "radiusKm.invalid")]
    [InlineData("page", "abc", "page.out-of-range")]
    [InlineData("page", "-7", "page.out-of-range")]
    [InlineData("pageSize", "99999999999", "pageSize.out-of-range")]
    public async Task UnreadableValue_Is400WithACodeOnTheFieldAndNeverTheValue(string field, string value, string code)
    {
        var result = await Call(
            type: field == "type" ? value : null,
            species: field == "species" ? value : null,
            sort: field == "sort" ? value : null,
            from: field == "from" ? value : null,
            to: field == "to" ? value : null,
            lat: field == "lat" ? value : null,
            lon: field == "lon" ? value : null,
            radiusKm: field == "radiusKm" ? value : null,
            page: field == "page" ? value : null,
            pageSize: field == "pageSize" ? value : null);

        var problem = result.ShouldBeOfType<ValidationProblem>();
        problem.ProblemDetails.Errors[field].ShouldBe([code]);
        JsonSerializer.Serialize(problem.ProblemDetails).ShouldNotContain(value);
        _search.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public async Task PageSize500_RadiusAbove100_AndPartialOrigin_AreValidationErrorsFromTheValidator()
    {
        var big = await Call(pageSize: "500");
        var radius = await Call(lat: "54", lon: "25", radiusKm: "101");
        var partial = await Call(lat: "54");

        big.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors["pageSize"].ShouldBe(["pageSize.out-of-range"]);
        radius.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors["radiusKm"].ShouldBe(["radiusKm.out-of-range"]);
        partial.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors["lat"].ShouldBe(["origin.incomplete"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    [Trait("AC", "FEAT-005/US-4/S8")]
    [Trait("AC", "FEAT-005/US-2/S7")]
    public async Task Response_HasTheCardFieldsOnly_AndOmitsAbsentMembers()
    {
        var id = Guid.NewGuid();
        var thumb = Guid.NewGuid();
        SetupSearch(
            new ListingSummaryRow(id, "Lost cat - Antakalnis", ListingType.Lost, Species.Cat, "Vilnius, Antakalnis", new DateOnly(2026, 10, 14), false, thumb, 2049.0, ListingBuilder.Now),
            new ListingSummaryRow(Guid.NewGuid(), "Found dog - Zverynas", ListingType.Found, Species.Dog, "Vilnius", new DateOnly(2026, 10, 13), true, null, null, ListingBuilder.Now));

        var result = await Call(lat: "54.7", lon: "25.3", radiusKm: "5");

        var body = result.ShouldBeOfType<Ok<ListingPageResponse>>().Value!;
        body.Total.ShouldBe(2);
        var json = JsonSerializer.Serialize(body, _json);
        using var doc = JsonDocument.Parse(json);
        var first = doc.RootElement.GetProperty("items")[0];
        first.GetProperty("approxDistanceKm").GetDouble().ShouldBe(2.0);
        first.GetProperty("type").GetString().ShouldBe("Lost");
        var second = doc.RootElement.GetProperty("items")[1];
        second.TryGetProperty("approxDistanceKm", out _).ShouldBeFalse();
        second.TryGetProperty("thumbnailPhotoId", out _).ShouldBeFalse();

        foreach (var forbidden in new[] { "description", "latitude", "longitude", "location", "email", "phone", "authorId", "chip", "contact" })
        {
            json.ShouldNotContain(forbidden, Case.Insensitive);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S7")]
    public void UnknownQueryMembers_AreNotPartOfTheBindingSurface()
    {
        var names = typeof(SearchListingsEndpoint).GetMethod(nameof(SearchListingsEndpoint.HandleAsync), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .GetParameters().Select(p => p.Name).ToList();

        names.ShouldBe(["handler", "cancellationToken", "type", "species", "from", "to", "q", "lat", "lon", "radiusKm", "sort", "page", "pageSize"]);
    }
}
