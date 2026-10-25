using System.Text;
using System.Text.Json;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Places;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Places;

/// <summary><c>POST /places/search</c> called as a method on a <see cref="DefaultHttpContext"/>: the guards first, then one answer per outcome of the service.</summary>
public sealed class PlaceSearchEndpointTests
{
    private static readonly PlaceSuggestion _item = new("Gedimino prospektas 1, Vilnius", "Gedimino prospektas", 54.68569, 25.28628);

    private readonly Mock<IPlaceSearchService> _search = new(MockBehavior.Strict);
    private readonly DefaultHttpContext _http = new();

    public PlaceSearchEndpointTests()
    {
        _http.Request.Method = "POST";
        _http.Request.Scheme = "https";
        _http.Request.Host = new HostString("localhost", 7201);
        _http.Request.ContentType = "application/json";
        _http.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.9");
        _http.User = SessionTicketFactory.CreatePrincipal(new AuthMe(Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10"), "anna.k@example.com", ["User"]), "sid-test-0123456789ab");
        _search.SetupGet(s => s.Enabled).Returns(true);
    }

    private void SetBody(string json) => _http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));

    private static string Body(string? query = "Gedimino pr 1 Vilnius") => JsonSerializer.Serialize(new { query });

    private void Returns(PlaceSearchResult result) =>
        _search.Setup(s => s.SearchAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(result);

    private async Task<(int Status, JsonElement Json, string Raw)> RunAsync()
    {
        var result = await PlaceSearchEndpoint.HandleAsync(_http, _search.Object);
        _http.Response.Body = new MemoryStream();
        await result.ExecuteAsync(_http);
        _http.Response.Body.Position = 0;
        var raw = await new StreamReader(_http.Response.Body).ReadToEndAsync(TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(raw);
        return (_http.Response.StatusCode, document.RootElement.Clone(), raw);
    }

    private void VerifyNoSearch() =>
        _search.Verify(s => s.SearchAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public async Task HandleAsync_Success_AnswersTheItemsAndTheAttributionOnly()
    {
        SetBody(Body());
        Returns(PlaceSearchResult.Found([_item]));

        var (status, json, raw) = await RunAsync();

        status.ShouldBe(200);
        json.EnumerateObject().Select(p => p.Name).ShouldBe(["items", "attribution"]);
        json.GetProperty("attribution").GetString().ShouldBe("Search by OpenStreetMap Nominatim, (c) OpenStreetMap contributors");
        var item = json.GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        item.EnumerateObject().Select(p => p.Name).ShouldBe(["label", "shortName", "latitude", "longitude"]);
        item.GetProperty("label").GetString().ShouldBe(_item.Label);
        item.GetProperty("shortName").GetString().ShouldBe(_item.ShortName);
        item.GetProperty("latitude").GetDouble().ShouldBe(54.68569);
        item.GetProperty("longitude").GetDouble().ShouldBe(25.28628);
        raw.ShouldNotContain("Gedimino pr 1 Vilnius", customMessage: "the query is not echoed");
        _http.Response.ContentType.ShouldStartWith("application/json");
        _http.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S4")]
    public async Task HandleAsync_NothingFound_Is200WithAnEmptyList()
    {
        SetBody(Body("zzzzqqq nowhere"));
        Returns(PlaceSearchResult.Found([]));

        var (status, json, _) = await RunAsync();

        status.ShouldBe(200);
        json.GetProperty("items").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S9")]
    public async Task HandleAsync_AnAnonymousCaller_Is401_AndNeverReachesTheService()
    {
        _http.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity());
        SetBody(Body());

        var (status, json, raw) = await RunAsync();

        status.ShouldBe(401);
        json.EnumerateObject().Select(p => p.Name).ShouldBe(["message"]);
        raw.ShouldNotContain("Gedimino");
        _search.Verify(s => s.Enabled, Times.Never);
        VerifyNoSearch();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S8")]
    public async Task HandleAsync_ASignedInPerson_IsPartitionedBySubject_AndAForwardedHeaderIsIgnored()
    {
        _http.Request.Headers["X-Forwarded-For"] = "198.51.100.1";
        SetBody(Body());
        Returns(PlaceSearchResult.Found([]));

        await RunAsync();

        _search.Verify(s => s.SearchAsync(It.IsAny<string?>(), "sub:3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Security")]
    [InlineData(null)]
    [InlineData("text/plain")]
    [InlineData("application/x-www-form-urlencoded")]
    [InlineData("multipart/form-data; boundary=x")]
    [InlineData("application/jsonp")]
    public async Task HandleAsync_AnythingButJson_Is415(string? contentType)
    {
        _http.Request.ContentType = contentType;
        SetBody(Body());

        var (status, json, _) = await RunAsync();

        status.ShouldBe(415);
        json.GetProperty("message").GetString().ShouldBe(UiText.BadRequest);
        VerifyNoSearch();
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Security")]
    public async Task HandleAsync_JsonWithACharset_IsAccepted()
    {
        _http.Request.ContentType = "application/json; charset=utf-8";
        SetBody(Body());
        Returns(PlaceSearchResult.Found([]));

        (await RunAsync()).Status.ShouldBe(200);
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Security")]
    [InlineData("Sec-Fetch-Site", "cross-site")]
    [InlineData("Sec-Fetch-Site", "same-site")]
    [InlineData("Sec-Fetch-Site", "none")]
    [InlineData("Origin", "https://evil.example")]
    [InlineData("Origin", "null")]
    [InlineData("Origin", "http://localhost:7201")]
    [InlineData("Origin", "https://localhost:7202")]
    public async Task HandleAsync_ACrossSiteRequest_IsRefusedBeforeTheBodyIsRead(string header, string value)
    {
        _http.Request.Headers[header] = value;
        SetBody(Body());

        var (status, json, _) = await RunAsync();

        status.ShouldBe(400);
        json.GetProperty("message").GetString().ShouldBe(UiText.ReloadAndTryAgain);
        VerifyNoSearch();
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Security")]
    public async Task HandleAsync_SameOriginHeaders_AreAccepted()
    {
        _http.Request.Headers["Sec-Fetch-Site"] = "same-origin";
        _http.Request.Headers["Origin"] = "https://localhost:7201";
        SetBody(Body());
        Returns(PlaceSearchResult.Found([]));

        (await RunAsync()).Status.ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Security")]
    public async Task HandleAsync_ABodyOver1KB_Is413_ByLengthAndWhileReading()
    {
        _http.Request.ContentLength = 1025;
        SetBody(Body());
        (await RunAsync()).Status.ShouldBe(413);

        var chunked = new DefaultHttpContext();
        chunked.Request.ContentType = "application/json";
        chunked.User = _http.User;
        chunked.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(Body(new string('a', 2000))));
        var result = await PlaceSearchEndpoint.HandleAsync(chunked, _search.Object);
        chunked.Response.Body = new MemoryStream();
        await result.ExecuteAsync(chunked);
        chunked.Response.StatusCode.ShouldBe(413);
        VerifyNoSearch();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S7")]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"query\":null}")]
    [InlineData("{\"query\":42}")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"query\":")]
    public async Task HandleAsync_AnUnreadableBody_Is400(string body)
    {
        SetBody(body);

        var (status, json, _) = await RunAsync();

        status.ShouldBe(400);
        json.GetProperty("message").GetString().ShouldBe(UiText.BadRequest);
        VerifyNoSearch();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S7")]
    [InlineData(1, "Type at least 3 characters.")]
    [InlineData(2, "Use at most 100 characters.")]
    [InlineData(3, "Remove hidden or control characters from the search.")]
    public async Task HandleAsync_ARefusedText_Is400WithTheFieldText(int problem, string message)
    {
        SetBody(Body("ab"));
        Returns(PlaceSearchResult.Invalid((PlaceQueryProblem)problem));

        var (status, json, _) = await RunAsync();

        status.ShouldBe(400);
        json.GetProperty("message").GetString().ShouldBe(message);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task HandleAsync_SwitchedOff_Is404_BeforeAnythingIsRead()
    {
        _search.SetupGet(s => s.Enabled).Returns(false);
        _http.Request.ContentType = "text/plain";
        SetBody("garbage");

        var (status, json, _) = await RunAsync();

        status.ShouldBe(404);
        json.GetProperty("message").GetString().ShouldBe(UiText.PlaceSearchUnavailable);
        VerifyNoSearch();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S8")]
    public async Task HandleAsync_RateLimited_Is429_WithTheWaitInTheBodyAndTheHeader()
    {
        SetBody(Body());
        Returns(PlaceSearchResult.RateLimited(TimeSpan.FromSeconds(41.2)));

        var (status, json, _) = await RunAsync();

        status.ShouldBe(429);
        json.GetProperty("message").GetString().ShouldBe("Too many searches. Wait a minute.");
        json.GetProperty("retryAfterSeconds").GetInt32().ShouldBe(42);
        _http.Response.Headers.RetryAfter.ToString().ShouldBe("42");
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S5")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_UnavailableOrDisabledAfterTheCheck_AnswersTheFixedText(bool disabled)
    {
        SetBody(Body());
        Returns(disabled ? PlaceSearchResult.Disabled() : PlaceSearchResult.Unavailable());

        var (code, json, raw) = await RunAsync();

        code.ShouldBe(disabled ? 404 : 503);
        json.GetProperty("message").GetString().ShouldBe("Address search is temporarily unavailable. Click the map instead.");
        json.EnumerateObject().Select(p => p.Name).ShouldBe(["message"]);
        raw.ShouldNotContain("nominatim", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S2")]
    [Trait("AC", "FEAT-008/US-1/S9")]
    public async Task MapPlaceSearch_RequiresASignedInUser_IsPostOnlyAndHiddenFromOpenApi()
    {
        await using var app = WebApplication.CreateBuilder().Build();

        app.MapPlaceSearch();

        var endpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().ShouldHaveSingleItem();
        endpoint.RoutePattern.RawText.ShouldBe("/places/search");
        endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.ShouldBe(["POST"]);
        endpoint.Metadata.GetMetadata<IAuthorizeData>().ShouldNotBeNull();
        endpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
        endpoint.Metadata.GetMetadata<IExcludeFromDescriptionMetadata>()!.ExcludeFromDescription.ShouldBeTrue();
        Should.Throw<ArgumentNullException>(() => PlaceSearchEndpoint.MapPlaceSearch(null!));
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Security")]
    public void Source_TheEndpointHasAReasonCommentForRequireAuthorization_AndNeverLogsTheQuery()
    {
        var code = File.ReadAllText(Path.Combine(TestSupport.SourceTree.WebProject, "Places", "PlaceSearchEndpoint.cs"));

        code.ShouldContain(".RequireAuthorization() //");
        code.ShouldNotContain("AllowAnonymous()");
        code.ShouldNotContain("ILogger");
        code.ShouldNotContain("Log.");
    }
}
