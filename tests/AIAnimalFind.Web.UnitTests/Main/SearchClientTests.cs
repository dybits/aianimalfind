using System.Net;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>The search call and its problem mapping: the query string is built from typed values only, failures become Web's own words.</summary>
public sealed class SearchClientTests
{
    private const string PageJson = """
        {"items":[{"id":"5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","title":"Lost cat - Antakalnis","type":"Lost","species":"Cat","areaText":"Vilnius, Antakalnis",
         "occurredOn":"2026-10-14","sightingOnly":false,"thumbnailPhotoId":"a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47","approxDistanceKm":2.1,"createdAt":"2026-10-14T12:00:00+00:00"},
         {"id":"6f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","title":"Found dog","type":"Found","species":"Dog","areaText":"Vilnius","occurredOn":"2026-10-13","sightingOnly":true,"createdAt":"2026-10-13T12:00:00+00:00"}],
         "page":1,"pageSize":20,"total":2}
        """;

    private readonly Mock<ISessionAccessToken> _tokens = new();

    private MainApiClient Create(StubHttpMessageHandler handler, string? token = null)
    {
        var options = new MainApiOptions { BaseUrl = "https://main.test/", Timeout = TimeSpan.FromSeconds(10), UploadTimeout = TimeSpan.FromSeconds(90) };
        _tokens.Setup(t => t.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(token);
        var http = new HttpClient(handler);
        MainApiClient.Configure(http, options);
        return new MainApiClient(http, Microsoft.Extensions.Options.Options.Create(options), _tokens.Object, new FakeLogger<MainApiClient>());
    }

    private static string Problem(string errors) =>
        $$"""{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"x","status":400,"errors":{{errors}},"traceId":"00-abc"}""";

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public async Task Search_Anonymous_WorksWithoutAToken_AndParsesTheCards()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, PageJson);

        var result = await Create(handler).SearchListingsAsync(new SearchListingsRequest(), TestContext.Current.CancellationToken);

        var request = handler.Requests.Single();
        request.Uri.ShouldBe(new Uri("https://main.test/api/listings?page=1&pageSize=20"));
        request.Authorization.ShouldBeNull();
        result.Value.Total.ShouldBe(2);
        result.Value.Items![0].ApproxDistanceKm.ShouldBe(2.1);
        result.Value.Items[1].ApproxDistanceKm.ShouldBeNull();
        result.Value.Items[1].ThumbnailPhotoId.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S2")]
    [Trait("AC", "FEAT-005/US-4/S3")]
    public async Task Search_EveryFilter_IsSentWithInvariantFormattingAndNothingElse()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, PageJson);
        var request = new SearchListingsRequest("Found", "Cat", new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 8), "grey collar", 54.7233, 25.3327, 5.5, "distance", 2, 20);

        await Create(handler).SearchListingsAsync(request, TestContext.Current.CancellationToken);

        handler.Requests.Single().Uri!.PathAndQuery.ShouldBe(
            "/api/listings?type=Found&species=Cat&from=2026-10-01&to=2026-10-08&q=grey%20collar&lat=54.7233&lon=25.3327&radiusKm=5.5&sort=distance&page=2&pageSize=20");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public async Task Search_TextIsEscaped_SoItCanNeverAddAParameterOrBreakTheRequest()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, PageJson);

        await Create(handler).SearchListingsAsync(new SearchListingsRequest(Text: "a&sort=distance#x%20 ü"), TestContext.Current.CancellationToken);

        var query = handler.Requests.Single().Uri!.Query;
        query.ShouldContain("q=a%26sort%3Ddistance%23x%2520%20%C3%BC");
        query.Split('&').Select(part => part.Split('=')[0]).ShouldBe(["?q", "page", "pageSize"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S2")]
    public async Task Search_NumbersUseTheInvariantCulture()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("lt-LT");
        try
        {
            var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, PageJson);

            await Create(handler).SearchListingsAsync(new SearchListingsRequest(Latitude: 54.7, Longitude: -25.3, RadiusKm: 5), TestContext.Current.CancellationToken);

            handler.Requests.Single().Uri!.Query.ShouldContain("lat=54.7&lon=-25.3&radiusKm=5");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void ToQueryString_OnAnotherPage_KeepsTheFiltersAndLeavesOutThePageSize()
    {
        var request = new SearchListingsRequest("Lost", Species: "Dog", Page: 1);

        request.ToQueryString(3).ShouldBe("type=Lost&species=Dog&page=3");
        new SearchListingsRequest().HasFilters.ShouldBeFalse();
        request.HasFilters.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public async Task Search_400_KeepsTheFieldCodesAndMapsThemToWebTexts()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.BadRequest, Problem("""{"radiusKm":["radiusKm.out-of-range"],"species":["species.invalid"]}"""));

        var failure = (await Create(handler).SearchListingsAsync(new SearchListingsRequest(), TestContext.Current.CancellationToken)).Failure;
        var errors = MainProblemMapper.MapSearch(failure);

        errors.First("radiusKm").ShouldBe(UiText.SearchRadiusInvalid);
        errors.First("species").ShouldBe(UiText.SearchSpeciesInvalid);
        errors.Summary.ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S6")]
    [InlineData("""{"surprise":["x.y"]}""")]
    [InlineData("""{"radiusKm":["something.new"]}""")]
    public void MapSearch_UnknownFieldOrCode_GetsTheGenericSummary(string errors)
    {
        var failure = new MainFailure(400, null, System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string[]>>(errors)!, null, null, null);

        MainProblemMapper.MapSearch(failure).Summary.ShouldBe([UiText.BadRequest]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S7")]
    public async Task Search_429_GetsTheWaitInWebsOwnWords()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.TooManyRequests, """{"type":"https://datatracker.ietf.org/doc/html/rfc6585#section-4","title":"Too Many Requests","status":429}""", retryAfter: "45");

        var failure = (await Create(handler).SearchListingsAsync(new SearchListingsRequest(), TestContext.Current.CancellationToken)).Failure;
        var errors = MainProblemMapper.MapSearch(failure);

        failure.StatusCode.ShouldBe(429);
        errors.Summary.ShouldBe([UiText.ListingThrottled("45 seconds")]);
        errors.RetryAfter.ShouldBe(TimeSpan.FromSeconds(45));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S7")]
    public void MapSearch_429WithoutAWait_IsThePlainText()
    {
        MainProblemMapper.MapSearch(new MainFailure(429, null, MainFailure.NoFieldErrors, null, null, null)).Summary.ShouldBe([UiText.TooManyRequestsWithoutWait]);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S1")]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Search_AnOutage_IsTheUnavailableText(HttpStatusCode status)
    {
        var handler = StubHttpMessageHandler.Responding(status, "{}");

        var failure = (await Create(handler).SearchListingsAsync(new SearchListingsRequest(), TestContext.Current.CancellationToken)).Failure;

        MainProblemMapper.MapSearch(failure).Summary.ShouldBe([UiText.ListingsUnavailable]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S8")]
    public void ListingSummaryWire_HasNoLocationDescriptionOrContactMember()
    {
        var names = typeof(ListingSummaryWire).GetProperties().Select(p => p.Name).ToList();

        names.ShouldNotContain(n => n.Contains("Latitude") || n.Contains("Longitude") || n.Contains("Location") || n.Contains("Description")
            || n.Contains("Email") || n.Contains("Phone") || n.Contains("Contact") || n.Contains("Chip"));
    }
}
