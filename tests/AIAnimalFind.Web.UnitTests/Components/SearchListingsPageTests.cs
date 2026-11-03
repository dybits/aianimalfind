using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The public search page rendered with a fake Main: cards, paging, filters, texts for refusals.</summary>
public sealed class SearchListingsPageTests : WebTestContext
{
    private static readonly Guid _photo = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();
    private SearchListingsRequest? _sent;

    public SearchListingsPageTests()
    {
        Services.AddSingleton(_main.Object);
        _main.Setup(m => m.SearchListingsAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SearchListingsRequest, CancellationToken>((request, _) => _sent = request)
            .ReturnsAsync(MainResult<ListingPageWire>.Success(Page(0)));
    }

    private static ListingSummaryWire Card(int n, double? km = null, bool photo = true) => new()
    {
        Id = Guid.Parse($"00000000-0000-0000-0000-{n:D12}"),
        Title = $"Lost cat {n} - Antakalnis",
        Type = n % 2 == 0 ? "Lost" : "Found",
        Species = "Cat",
        AreaText = "Vilnius, Antakalnis",
        OccurredOn = new DateOnly(2026, 10, 14),
        ThumbnailPhotoId = photo ? _photo : null,
        ApproxDistanceKm = km,
        CreatedAt = new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero),
    };

    private static ListingPageWire Page(int total, int page = 1, params ListingSummaryWire[] items) =>
        new() { Items = [.. items], Page = page, PageSize = 20, Total = total };

    private void Returns(ListingPageWire page) =>
        _main.Setup(m => m.SearchListingsAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SearchListingsRequest, CancellationToken>((request, _) => _sent = request)
            .ReturnsAsync(MainResult<ListingPageWire>.Success(page));

    private void Fails(MainFailure failure) =>
        _main.Setup(m => m.SearchListingsAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Failed(failure));

    private IRenderedComponent<SearchListings> Render(string query = "")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/listings" + query);
        return Render<SearchListings>(p => p.AddCascadingValue(_http));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void Browse_ShowsTwentyCards_AndANextPageLink()
    {
        Returns(Page(30, 1, [.. Enumerable.Range(1, 20).Select(n => Card(n))]));

        var cut = Render();

        cut.FindAll("li.listing-card").Count.ShouldBe(20);
        cut.Find("[data-total]").TextContent.ShouldBe("30 listings found");
        cut.Find("a[rel='next']").GetAttribute("href").ShouldBe("/listings?page=2");
        cut.FindAll("a[rel='prev']").ShouldBeEmpty();
        _sent.ShouldBe(new SearchListingsRequest());
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void Browse_SecondPage_HasPreviousAndNoNext_AndKeepsTheFilters()
    {
        Returns(Page(30, 2, [.. Enumerable.Range(21, 10).Select(n => Card(n))]));

        var cut = Render("?species=Cat&page=2");

        cut.Find("a[rel='prev']").GetAttribute("href").ShouldBe("/listings?species=Cat&page=1");
        cut.FindAll("a[rel='next']").ShouldBeEmpty();
        _sent!.Page.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void Card_ShowsTypeBadgeSpeciesAreaDateAndALazyThumbnail()
    {
        Returns(Page(1, 1, Card(2)));

        var card = Render().Find("li.listing-card");

        card.QuerySelector("a")!.GetAttribute("href").ShouldBe("/listings/00000000-0000-0000-0000-000000000002");
        card.TextContent.ShouldContain("Lost cat 2 - Antakalnis");
        card.QuerySelector(".badge-type-lost")!.TextContent.ShouldBe("Lost");
        card.TextContent.ShouldContain("Cat");
        card.TextContent.ShouldContain("Vilnius, Antakalnis, 14 October 2026");
        var image = card.QuerySelector("img")!;
        image.GetAttribute("loading").ShouldBe("lazy");
        image.GetAttribute("src")!.ShouldEndWith("/thumb");
        image.GetAttribute("src")!.ShouldContain("00000000-0000-0000-0000-000000000002");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void Card_WithoutAPhoto_ShowsAPlaceholderNotAnImage()
    {
        Returns(Page(1, 1, Card(1, photo: false)));

        var card = Render().Find("li.listing-card");

        card.QuerySelectorAll("img").ShouldBeEmpty();
        card.QuerySelector(".no-photo").ShouldNotBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S2")]
    [InlineData(2.1, "About 2.1 km away")]
    [InlineData(2.0, "About 2.0 km away")]
    [InlineData(0.0, "About 0.0 km away")]
    [InlineData(12.34, "About 12.3 km away")]
    public void Card_Distance_IsShownWithOneDecimal(double km, string expected)
    {
        Returns(Page(1, 1, Card(1, km)));

        Render("?lat=54.7&lon=25.3&radiusKm=5").Find("[data-distance]").TextContent.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void Card_WithoutAnOrigin_ShowsNoDistance()
    {
        Returns(Page(1, 1, Card(1)));

        Render().FindAll("[data-distance]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S2")]
    public void Search_FromAPoint_SendsTheTypedOrigin_SortsByDistanceByDefault_AndFillsTheForm()
    {
        Returns(Page(1, 1, Card(1, 2.1)));

        var cut = Render("?species=cat&lat=54.7233&lon=25.3327&radiusKm=5");

        _sent.ShouldBe(new SearchListingsRequest(Species: "Cat", Latitude: 54.7233, Longitude: 25.3327, RadiusKm: 5, Sort: "distance"));
        cut.Find("#lat").GetAttribute("value").ShouldBe("54.7233");
        cut.Find("#lon").GetAttribute("value").ShouldBe("25.3327");
        cut.Find("#radiusKm").GetAttribute("value").ShouldBe("5");
        cut.Find("#species option[selected]").GetAttribute("value").ShouldBe("Cat");
        cut.Find("#sort option[selected]").GetAttribute("value").ShouldBe("distance");
        cut.Find("#sort").HasAttribute("disabled").ShouldBeFalse();
        cut.Find("details").HasAttribute("open").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S2")]
    public void SortSelect_WithoutAnOrigin_IsDisabled_AndTheFilterPanelIsClosed()
    {
        var cut = Render();

        cut.Find("#sort").HasAttribute("disabled").ShouldBeTrue();
        cut.Find("details").HasAttribute("open").ShouldBeFalse();
        cut.Find("form").GetAttribute("method").ShouldBe("get");
        cut.Find("form").GetAttribute("action").ShouldBe("/listings");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S2")]
    public void Form_HasTheLocationButtonHookAndTheManualFallback()
    {
        var cut = Render();

        var button = cut.Find("[data-location-button]");
        button.HasAttribute("hidden").ShouldBeTrue();
        button.GetAttribute("data-latitude-input").ShouldBe("lat");
        button.GetAttribute("data-longitude-input").ShouldBe("lon");
        cut.Find("#lat").ShouldNotBeNull();
        cut.Find("#lon").ShouldNotBeNull();
        cut.Find("label[for='lat']").TextContent.ShouldBe("Latitude");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S3")]
    public void Search_TypeAndDateRange_AreReadAndRoundTrip()
    {
        Returns(Page(1, 1, Card(1)));

        var cut = Render("?type=found&from=2026-10-07&to=2026-10-14");

        _sent.ShouldBe(new SearchListingsRequest(Type: "Found", From: new DateOnly(2026, 10, 7), To: new DateOnly(2026, 10, 14)));
        cut.Find("#type option[selected]").GetAttribute("value").ShouldBe("Found");
        cut.Find("#from").GetAttribute("value").ShouldBe("2026-10-07");
        cut.Find("#to").GetAttribute("value").ShouldBe("2026-10-14");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S5")]
    public void NoResults_ShowsTheStoryTextAndAClearFiltersLink()
    {
        Returns(Page(0));

        var cut = Render("?species=Bird");

        cut.Find("[data-no-results]").TextContent.ShouldBe("No listings match. Try a larger radius or fewer filters.");
        cut.FindAll("li.listing-card").ShouldBeEmpty();
        cut.FindAll(".empty a").Single(a => a.TextContent == "Clear filters" && a.ClassList.Contains("button")).GetAttribute("href").ShouldBe("/listings");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S6")]
    [InlineData("?species=Unicorn", "species")]
    [InlineData("?type=Cat", "type")]
    [InlineData("?from=yesterday", "from")]
    [InlineData("?lat=north&lon=1&radiusKm=1", "lat")]
    [InlineData("?lat=1&lon=1&radiusKm=big", "radiusKm")]
    [InlineData("?page=abc", "page")]
    [InlineData("?sort=price", "sort")]
    public void UnreadableAddress_ShowsTheFieldTextAndNeverAsksMain(string query, string field)
    {
        var cut = Render(query);

        // Never a search with a guess; a bad point or radius only asks for the previous results (same filters, no point).
        _main.Verify(m => m.SearchListingsAsync(It.Is<SearchListingsRequest>(r => (field != "lat" && field != "radiusKm") || r.HasOrigin), It.IsAny<CancellationToken>()), Times.Never);
        field.Length.ShouldBeGreaterThan(0);
        (cut.FindAll(".field-error").Count + cut.FindAll("[data-search-message]").Count).ShouldBeGreaterThan(0);
        _http.Response.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        cut.Markup.ShouldNotContain("Unicorn");
        cut.Markup.ShouldNotContain("yesterday");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public void MainRefuses_RadiusAbove100_ShowsTheRadiusText()
    {
        Fails(new MainFailure(400, null, new Dictionary<string, string[]> { ["radiusKm"] = ["radiusKm.out-of-range"] }, null, "t", null));

        var cut = Render("?lat=54&lon=25&radiusKm=500");

        cut.Find("#radiusKm-error").TextContent.ShouldContain("Enter a radius between 1 and 100 km.");
        cut.Find("#radiusKm").GetAttribute("aria-invalid").ShouldBe("true");
        cut.Find("#radiusKm").GetAttribute("aria-describedby")!.ShouldContain("radiusKm-error");
        _http.Response.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S7")]
    public void MainThrottles_ShowsTheWaitText_AndStatus429()
    {
        Fails(new MainFailure(429, null, MainFailure.NoFieldErrors, TimeSpan.FromSeconds(30), null, null));

        var cut = Render();

        cut.Find("[data-search-message]").TextContent.ShouldBe(UiText.ListingThrottled("30 seconds"));
        _http.Response.StatusCode.ShouldBe(StatusCodes.Status429TooManyRequests);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void MainDown_ShowsTheUnavailableText_AndStatus503()
    {
        Fails(MainFailure.Unavailable(MainUnavailableReason.Timeout));

        var cut = Render();

        cut.Find("[data-search-message]").TextContent.ShouldBe(UiText.ListingsUnavailable);
        _http.Response.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S8")]
    public void Page_NeverShowsCoordinatesOrPrivateData_OnlyTheDistance()
    {
        Returns(Page(1, 1, Card(1, 2.1)));

        var markup = Render("?lat=54.7233&lon=25.3327&radiusKm=5").Find("ul.listing-list").InnerHtml;

        markup.ShouldNotContain("54.");
        markup.ShouldNotContain("25.3");
        markup.ShouldNotContain("@");
        markup.ShouldContain("About 2.1 km away");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S4")]
    public void Page_ListsWhatMainReturns_NothingIsFilteredOrAddedLocally()
    {
        Returns(Page(2, 1, Card(1), Card(2)));

        var cut = Render();

        cut.FindAll("li.listing-card").Select(li => li.QuerySelector("a")!.TextContent).ShouldBe(["Lost cat 1 - Antakalnis", "Lost cat 2 - Antakalnis"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void Page_IsAnonymousOnPurpose()
    {
        typeof(SearchListings).GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), false).ShouldNotBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void LastAllowedPage_HasNoNextLink_EvenWithMoreResults()
    {
        Returns(Page(5000, 100, Card(1)));

        var cut = Render("?page=100");

        cut.FindAll("a[rel='next']").ShouldBeEmpty();
        cut.FindAll("a[rel='prev']").ShouldNotBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void PageBeyondTheLast_SaysNoMoreResults_AndLinksToThePageOne()
    {
        Returns(Page(30, 50));

        var cut = Render("?species=Cat&page=50");

        cut.Find("[data-no-more]").TextContent.ShouldBe("No more results.");
        cut.Find("a[rel='first']").GetAttribute("href").ShouldBe("/listings?species=Cat&page=1");
        cut.FindAll("a[rel='next']").ShouldBeEmpty();
        cut.FindAll("a[rel='prev']").ShouldBeEmpty();
    }
}
