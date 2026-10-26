using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.Places;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>
/// The picker on the public search page (FEAT-008 US-3): the map, the pin and the coordinates for everyone; the address search (a POST form
/// with link suggestions) for signed-in people only. The geocoder and Main are Moq mocks; nothing touches the network.
/// </summary>
public sealed class SearchPickerTests : WebTestContext
{
    private static readonly PlaceSuggestion _antakalnis = new("Antakalnis, Vilnius, Lithuania", "Antakalnis", 54.69331, 25.31442);

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public SearchPickerTests()
    {
        Services.AddSingleton(_main.Object);
        _main.Setup(m => m.SearchListingsAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Success(new ListingPageWire { Items = [], Page = 1, PageSize = 20, Total = 0 }));
    }

    private void SignIn() => _http.User = User();

    private IRenderedComponent<SearchListings> Render(string query = "")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/listings" + query);
        return Render<SearchListings>(p => p.AddCascadingValue(_http));
    }

    private static void SetPosted(IRenderedComponent<SearchListings> cut, string? address)
    {
        var type = typeof(SearchListings).GetNestedType("AddressSearchInput", BindingFlags.NonPublic)!;
        var input = Activator.CreateInstance(type)!;
        type.GetProperty("PlaceQuery")!.SetValue(input, address);
        typeof(SearchListings).GetProperty("PlaceFormPosted", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cut.Instance, input);
    }

    private static async Task PostAddressAsync(IRenderedComponent<SearchListings> cut, string? address)
    {
        SetPosted(cut, address);
        await cut.Find("form[method=post]").SubmitAsync();
    }

    private void FindsNothingBut(PlaceSearchResult result) =>
        PlaceSearchMock.Setup(s => s.SearchAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(result);

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S1")]
    public void NoPoint_TheControlIsCollapsed_AndItsFieldsKeepTheGetNames()
    {
        var cut = Render();

        var details = cut.Find("details[data-search-place]");
        details.HasAttribute("open").ShouldBeFalse();
        details.QuerySelector("summary")!.TextContent.ShouldBe("Search near a place");
        foreach (var name in new[] { "lat", "lon", "radiusKm" })
        {
            var field = cut.Find($"input#{name}");
            field.GetAttribute("name").ShouldBe(name);
            field.GetAttribute("form").ShouldBe("search-form");
        }

        cut.Find("form#search-form").GetAttribute("method").ShouldBe("get");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S1")]
    public void WithAPoint_TheControlIsOpen_AndThePickerAsksForThreeDecimalsAndKilometres()
    {
        var cut = Render("?lat=54.693&lon=25.314&radiusKm=5");

        cut.Find("details[data-search-place]").HasAttribute("open").ShouldBeTrue();
        var picker = cut.Find("[data-location-picker]");
        picker.GetAttribute("data-mode").ShouldBe("search");
        picker.GetAttribute("data-decimals").ShouldBe("3");
        picker.GetAttribute("data-radius-unit").ShouldBe("km");
        picker.GetAttribute("data-latitude-input").ShouldBe("lat");
        picker.GetAttribute("data-longitude-input").ShouldBe("lon");
        picker.GetAttribute("data-radius-input").ShouldBe("radiusKm");
        picker.GetAttribute("data-tile-url").ShouldBe(MapOptions.OpenStreetMapTiles);
        cut.Find("[data-map]").GetAttribute("role").ShouldBe("application");
        cut.Find("[data-map-attribution]").TextContent.ShouldBe("(c) OpenStreetMap contributors");
        cut.Find("input#radiusKm").GetAttribute("value").ShouldBe("5");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S4")]
    public void AnInvalidRadius_OpensTheControl_AndShowsTheMessageAtTheField()
    {
        _main.Setup(m => m.SearchListingsAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Failed(new MainFailure(400, null, new Dictionary<string, string[]> { ["radiusKm"] = ["radiusKm.out-of-range"] }, null, "t", null)));

        var cut = Render("?lat=54&lon=25&radiusKm=500");

        cut.Find("details[data-search-place]").HasAttribute("open").ShouldBeTrue();
        cut.Find("#radiusKm-error").TextContent.ShouldContain("Enter a radius between 1 and 100 km.");
        cut.Find("#radiusKm").GetAttribute("aria-invalid").ShouldBe("true");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S2")]
    public void Anonymous_GetsTheMapAndTheCoordinates_ButNoAddressBox_AndASignInLinkBackToTheSearch()
    {
        var cut = Render("?species=Dog&lat=54.693&lon=25.314&radiusKm=5");

        cut.FindAll("[data-map]").Count.ShouldBe(1);
        cut.FindAll("input#lat, input#lon, input#radiusKm").Count.ShouldBe(3);
        cut.FindAll("form[method=post]").ShouldBeEmpty();
        cut.FindAll("#placeQuery").ShouldBeEmpty();
        cut.Find("[data-location-picker]").HasAttribute("data-search-url").ShouldBeFalse();
        var note = cut.Find("[data-address-sign-in]");
        note.TextContent.ShouldStartWith("Sign in to search by address");
        note.QuerySelector("a")!.GetAttribute("href")
            .ShouldBe("/login?returnUrl=" + Uri.EscapeDataString("/listings?species=Dog&lat=54.693&lon=25.314&radiusKm=5&sort=distance&page=1"));
        PlaceSearchMock.Verify(s => s.SearchAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S2")]
    public async Task AnAnonymousPost_IsIgnored_NoGeocoderCall_NoSuggestions()
    {
        var cut = Render();
        SetPosted(cut, "Antakalnis");
        var handler = typeof(SearchListings).GetMethod("HandlePlaceSearchAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

        await cut.InvokeAsync(() => (Task)handler.Invoke(cut.Instance, null)!);

        PlaceSearchMock.Verify(s => s.SearchAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        cut.FindAll("a.suggestion").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S2")]
    public void SignedIn_GetsTheAddressSearch_AsAPostForm_AndTheJavaScriptEndpoint()
    {
        SignIn();

        var cut = Render();

        var form = cut.Find("form[method=post]");
        form.QuerySelector("input#placeQuery")!.GetAttribute("name").ShouldBe("PlaceFormPosted.PlaceQuery");
        cut.Find("[data-location-picker]").GetAttribute("data-search-url").ShouldBe("/places/search");
        cut.FindAll("[data-address-sign-in]").ShouldBeEmpty();
        cut.Find("label[for='placeQuery']").TextContent.ShouldBe("Search address or place");
        cut.Find("[data-place-search]").TextContent.ShouldBe("Find address");
        cut.Find("[data-map-fallback]").TextContent.ShouldContain("Find address");
        cut.Find("fieldset legend").TextContent.ShouldBe("Search point");
        cut.Find("fieldset").QuerySelectorAll("input#lat, input#lon, input#radiusKm").Length.ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S6")]
    public async Task SignedIn_PostedAddress_BecomesLinks_WithTheFiltersKept_AndTheAddressInNoHref()
    {
        SignIn();
        PlaceSearchMock.Setup(s => s.SearchAsync("Antakalnis Vilnius", "sub:3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10", It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlaceSearchResult.Found([_antakalnis]));
        var cut = Render("?type=Lost&species=Dog&radiusKm=5");

        await PostAddressAsync(cut, "Antakalnis Vilnius");

        var links = cut.FindAll("a.suggestion");
        links.Count.ShouldBe(1);
        links[0].TextContent.ShouldBe("Antakalnis, Vilnius, Lithuania");
        links[0].GetAttribute("href").ShouldBe("/listings?type=Lost&species=Dog&lat=54.693&lon=25.314&radiusKm=5&sort=distance&page=1");
        foreach (var anchor in cut.FindAll("a[href]"))
        {
            anchor.GetAttribute("href")!.ShouldNotContain("Antakalnis", Case.Insensitive);
            anchor.GetAttribute("href")!.ShouldNotContain("Vilnius", Case.Insensitive);
        }

        cut.Find("details[data-search-place]").HasAttribute("open").ShouldBeTrue();
        cut.Markup.ShouldContain("Search by OpenStreetMap Nominatim, (c) OpenStreetMap contributors");
        cut.Find("form[method=post]").HasAttribute("action").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S6")]
    public async Task SignedIn_WithoutARadius_TheLinkUsesTenKilometres()
    {
        SignIn();
        FindsNothingBut(PlaceSearchResult.Found([_antakalnis]));
        var cut = Render();

        await PostAddressAsync(cut, "Antakalnis");

        cut.Find("a.suggestion").GetAttribute("href").ShouldBe("/listings?lat=54.693&lon=25.314&radiusKm=10&sort=distance&page=1");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S6")]
    public async Task SignedIn_HostileSuggestionText_IsEncoded()
    {
        SignIn();
        FindsNothingBut(PlaceSearchResult.Found([new PlaceSuggestion("<script>alert(1)</script>", "x", 54.1, 25.1)]));
        var cut = Render();

        await PostAddressAsync(cut, "anything");

        cut.Markup.ShouldNotContain("<script>alert");
        cut.Find("a.suggestion").TextContent.ShouldBe("<script>alert(1)</script>");
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-3/S5")]
    [InlineData(0, "No places found. Click the map or try a different spelling.")]
    [InlineData(1, "Too many searches. Wait a minute.")]
    [InlineData(2, "Address search is temporarily unavailable. Click the map instead.")]
    public async Task SignedIn_NothingFoundOrRefused_ShowsTheStoryText_OnAnOrdinaryPage(int kind, string text)
    {
        SignIn();
        FindsNothingBut(kind switch
        {
            0 => PlaceSearchResult.Found([]),
            1 => PlaceSearchResult.RateLimited(TimeSpan.FromSeconds(30)),
            _ => PlaceSearchResult.Unavailable(),
        });
        var cut = Render("?species=Cat");

        await PostAddressAsync(cut, "Antakalnis");

        cut.Find("#place-status").TextContent.ShouldBe(text);
        cut.FindAll("a.suggestion").ShouldBeEmpty();
        _http.Response.StatusCode.ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S4")]
    public async Task SignedIn_TooShortAddress_ShowsTheFieldMessage()
    {
        SignIn();
        FindsNothingBut(PlaceSearchResult.Invalid(PlaceQueryProblem.TooShort));
        var cut = Render();

        await PostAddressAsync(cut, "ab");

        cut.Find("#placeQuery-error").TextContent.ShouldContain("Type at least 3 characters.");
        cut.Find("#placeQuery").GetAttribute("aria-invalid").ShouldBe("true");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S3")]
    public async Task ThePoint_IsOnlyInTheRequestAndTheLinks_NothingIsStoredByThePage()
    {
        SignIn();
        FindsNothingBut(PlaceSearchResult.Found([_antakalnis]));
        var cut = Render("?lat=54.693&lon=25.314&radiusKm=5");

        await PostAddressAsync(cut, "Antakalnis");

        _http.Response.Headers.ContainsKey("Set-Cookie").ShouldBeFalse();
        _http.Features.Get<ISessionFeature>().ShouldBeNull();
        _main.Verify(m => m.SearchListingsAsync(It.Is<SearchListingsRequest>(r => r.Latitude == 54.693 && r.Longitude == 25.314 && r.RadiusKm == 5), It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S5")]
    public void NoResults_ShowsTheStoryText()
    {
        var cut = Render("?lat=54.693&lon=25.314&radiusKm=1");

        cut.Find("[data-no-results]").TextContent.ShouldBe("No listings match. Try a larger radius or fewer filters.");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S2")]
    public void GeocodingOff_NoAddressBox_AndNoSignInPrompt_TheMapStays()
    {
        SetGeocoding(enabled: false);

        var cut = Render();

        cut.FindAll("#placeQuery").ShouldBeEmpty();
        cut.FindAll("[data-address-sign-in]").ShouldBeEmpty();
        cut.FindAll("[data-map]").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S6")]
    public void MapOff_TheCoordinatesFieldsAndTheNoJavaScriptTextRemain()
    {
        SetMap(enabled: false);

        var cut = Render();

        cut.FindAll("[data-map]").ShouldBeEmpty();
        cut.Find("[data-map-fallback]").TextContent.ShouldBe(UiText.SearchMapNeedsJavaScriptAnonymous);
        cut.Find("[data-map-fallback]").TextContent.ShouldNotContain("address", Case.Insensitive);
        cut.Find("[data-location-picker]").GetAttribute("data-map-enabled").ShouldBe("false");
        cut.FindAll("input#lat, input#lon, input#radiusKm").Count.ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S1")]
    public void TheLocationButton_StaysOnThreeDecimals_AndHiddenWithoutJavaScript()
    {
        var button = Render().Find("button[data-location-button]");

        button.HasAttribute("hidden").ShouldBeTrue();
        button.GetAttribute("data-decimals").ShouldBe("3");
        button.GetAttribute("data-latitude-input").ShouldBe("lat");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S2")]
    public void ThePage_RemainsPublic_AllowAnonymous()
    {
        typeof(SearchListings).GetCustomAttributes(typeof(AllowAnonymousAttribute), inherit: true).ShouldNotBeEmpty();
    }
}
