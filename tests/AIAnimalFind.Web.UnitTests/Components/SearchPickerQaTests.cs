using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.Places;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>QA edge cases for FEAT-008 PR 2 (US-3): 3-decimal links, radius bounds, address never in an address, anonymous path, sign-in return, Find address.</summary>
public sealed class SearchPickerQaTests : WebTestContext
{
    private static readonly PlaceSuggestion _antakalnis = new("Antakalnis, Vilnius, Lithuania", "Antakalnis", 54.69331, 25.31442);

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public SearchPickerQaTests()
    {
        Services.AddSingleton(_main.Object);
        _main.Setup(m => m.SearchListingsAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Success(new ListingPageWire { Items = [], Page = 1, PageSize = 20, Total = 0 }));
    }

    private IRenderedComponent<SearchListings> Render(string query = "")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/listings" + query);
        return Render<SearchListings>(p => p.AddCascadingValue(_http));
    }

    private static async Task PostAddressAsync(IRenderedComponent<SearchListings> cut, string? address)
    {
        var type = typeof(SearchListings).GetNestedType("AddressSearchInput", BindingFlags.NonPublic)!;
        var input = Activator.CreateInstance(type)!;
        type.GetProperty("PlaceQuery")!.SetValue(input, address);
        typeof(SearchListings).GetProperty("PlaceFormPosted", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cut.Instance, input);
        await cut.Find("form[method=post]").SubmitAsync();
    }

    private void GeocoderAnswers(PlaceSearchResult result) =>
        PlaceSearchMock.Setup(s => s.SearchAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(result);

    private void GeocoderWasAsked(Times times) =>
        PlaceSearchMock.Verify(s => s.SearchAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), times);

    // ---- 3 decimals at the boundaries -------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-008/US-3/S1")]
    [InlineData(54.68649, 25.0004, "lat=54.686&lon=25")]
    [InlineData(54.68651, 25.0006, "lat=54.687&lon=25.001")]
    [InlineData(-54.68651, -25.0006, "lat=-54.687&lon=-25.001")]
    [InlineData(-0.00049, 0.00049, "lat=0&lon=0")]
    [InlineData(89.9996, 179.9996, "lat=90&lon=180")]
    [InlineData(-89.9996, -179.9996, "lat=-90&lon=-180")]
    [InlineData(54.1, 25.12, "lat=54.1&lon=25.12")]
    [InlineData(54.123456789, 25.987654321, "lat=54.123&lon=25.988")]
    public void PlaceLink_RoundsToThreeDecimals_AtTheBoundaries_WithoutTrailingZerosOrNegativeZero(double latitude, double longitude, string expected)
    {
        var link = new SearchListingsRequest().PlaceLink(latitude, longitude);

        link.ShouldContain("?" + expected + "&");
        link.ShouldNotContain("-0&");
        link.Contains('E', StringComparison.Ordinal).ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-3/S1")]
    [InlineData(54.68649, 25.0004)]
    [InlineData(-0.00049, 0.00049)]
    [InlineData(89.9996, 179.9996)]
    public void PlaceLink_TheRoundedPointIsAlwaysAValidPointForTheSearch(double latitude, double longitude)
    {
        var link = new SearchListingsRequest().PlaceLink(latitude, longitude);
        var pairs = link["/listings?".Length..].Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => p[1]);

        Math.Abs(double.Parse(pairs["lat"], System.Globalization.CultureInfo.InvariantCulture)).ShouldBeLessThanOrEqualTo(90);
        Math.Abs(double.Parse(pairs["lon"], System.Globalization.CultureInfo.InvariantCulture)).ShouldBeLessThanOrEqualTo(180);
        pairs["lat"].Split('.').ElementAtOrDefault(1)?.Length.ShouldBeLessThanOrEqualTo(3);
        pairs["lon"].Split('.').ElementAtOrDefault(1)?.Length.ShouldBeLessThanOrEqualTo(3);
    }

    // ---- radius 1-100, default 10 -------------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-008/US-3/S4")]
    [InlineData(null, "radiusKm=10")]
    [InlineData(1d, "radiusKm=1&")]
    [InlineData(100d, "radiusKm=100&")]
    [InlineData(7.5, "radiusKm=7.5&")]
    public void PlaceLink_KeepsTheCurrentRadius_OrUsesTheTenKilometreDefault(double? radius, string expected)
    {
        new SearchListingsRequest(RadiusKm: radius).PlaceLink(54.7, 25.3).ShouldContain(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S4")]
    public void TheRadiusField_AsksFor1To100Km()
    {
        var field = Render().Find("input#radiusKm");

        field.GetAttribute("min").ShouldBe("1");
        field.GetAttribute("max").ShouldBe("100");
        field.GetAttribute("name").ShouldBe("radiusKm");
        field.GetAttribute("form").ShouldBe("search-form");
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-3/S4")]
    [InlineData("1", 1d)]
    [InlineData("100", 100d)]
    [InlineData("10", 10d)]
    [InlineData(" 7.5 ", 7.5)]
    [InlineData("0", 0d)]
    [InlineData("101", 101d)]
    [InlineData("-5", -5d)]
    public void ARadiusThatCanBeRead_GoesToMain_WhichOwnsTheRangeCheck(string radius, double expected)
    {
        Render("?lat=54.7&lon=25.3&radiusKm=" + Uri.EscapeDataString(radius));

        _main.Verify(m => m.SearchListingsAsync(It.Is<SearchListingsRequest>(r => r.RadiusKm == expected), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-3/S4")]
    [InlineData("big")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1,5")]
    public void ARadiusThatCannotBeRead_IsRefusedAtTheField_AndMainIsNeverAskedWithAGuess(string radius)
    {
        var cut = Render("?lat=54.7&lon=25.3&radiusKm=" + Uri.EscapeDataString(radius));

        cut.Find("#radiusKm-error").TextContent.Trim().ShouldNotBeEmpty();
        cut.Find("#radiusKm").GetAttribute("aria-invalid").ShouldBe("true");
        cut.Find("details[data-search-place]").HasAttribute("open").ShouldBeTrue();
        _http.Response.StatusCode.ShouldBe(400);
        // Never a search with the unreadable radius; only the list without the point is asked for (the previous results stay).
        _main.Verify(m => m.SearchListingsAsync(It.Is<SearchListingsRequest>(r => r.HasOrigin || r.RadiusKm != null), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S4")]
    public void APointWithoutARadius_GetsTheTenKilometreDefault_InTheFieldAndInTheRequest()
    {
        var cut = Render("?lat=54.7&lon=25.3");

        cut.Find("#radiusKm").GetAttribute("value").ShouldBe("10");
        _main.Verify(m => m.SearchListingsAsync(It.Is<SearchListingsRequest>(r => r.Latitude == 54.7 && r.Longitude == 25.3 && r.RadiusKm == 10), It.IsAny<CancellationToken>()), Times.Once);
        cut.FindAll("#lat-error").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S4")]
    public void TheDefaultRadiusAlone_IsNotASearchOrigin_AndOpensNothing()
    {
        var cut = Render("?radiusKm=10");

        cut.Find("#radiusKm").GetAttribute("value").ShouldBe("10");
        _main.Verify(m => m.SearchListingsAsync(It.Is<SearchListingsRequest>(r => r.RadiusKm == null && r.Latitude == null), It.IsAny<CancellationToken>()), Times.Once);
        cut.Find("details[data-search-place]").HasAttribute("open").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S4")]
    public void NoPoint_TheRadiusFieldStillShowsTheDefault_SoNoJavaScriptIsNeeded()
    {
        Render().Find("#radiusKm").GetAttribute("value").ShouldBe("10");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S4")]
    public void AnInvalidRadius_KeepsThePreviousResultsOfTheSameFilters_NextToTheMessage()
    {
        _main.Setup(m => m.SearchListingsAsync(It.Is<SearchListingsRequest>(r => r.HasOrigin), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Failed(new MainFailure(400, null, new Dictionary<string, string[]> { ["radiusKm"] = ["radiusKm.out-of-range"] }, null, "t", null)));
        _main.Setup(m => m.SearchListingsAsync(It.Is<SearchListingsRequest>(r => !r.HasOrigin), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Success(new ListingPageWire
            {
                Items = [new ListingSummaryWire { Id = Guid.NewGuid(), Title = "Lost cat - Antakalnis", Type = "Lost", Species = "Cat", AreaText = "Vilnius", OccurredOn = new DateOnly(2026, 10, 14), CreatedAt = DateTimeOffset.UnixEpoch }],
                Page = 1,
                PageSize = 20,
                Total = 1,
            }));

        var cut = Render("?species=Cat&lat=54&lon=25&radiusKm=500");

        cut.Find("#radiusKm-error").TextContent.ShouldContain("Enter a radius between 1 and 100 km.");
        cut.FindAll("li.listing-card").Count.ShouldBe(1);
        _main.Verify(m => m.SearchListingsAsync(It.Is<SearchListingsRequest>(r => !r.HasOrigin && r.Species == "Cat" && r.Sort == null), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-3/S4")]
    [InlineData("?lat=91&lon=25&radiusKm=5", "lat")]
    [InlineData("?lat=54&lon=181&radiusKm=5", "lon")]
    [InlineData("?lat=abc&lon=25&radiusKm=5", "lat")]
    [InlineData("?lat=54&lon=Infinity&radiusKm=5", "lon")]
    public void AnInvalidPoint_OpensTheControl_AndTheCoordinatesKeepWhatWasTyped(string query, string field)
    {
        if (field == "lat" && query.Contains("lat=91", StringComparison.Ordinal) || field == "lon" && query.Contains("lon=181", StringComparison.Ordinal))
        {
            _main.Setup(m => m.SearchListingsAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(MainResult<ListingPageWire>.Failed(new MainFailure(400, null, new Dictionary<string, string[]> { [field] = [field + ".out-of-range"] }, null, "t", null)));
        }

        var cut = Render(query);

        cut.Find("details[data-search-place]").HasAttribute("open").ShouldBeTrue();
        cut.Find("#" + field + "-error").TextContent.Trim().ShouldNotBeEmpty();
        cut.Find("#" + field).GetAttribute("aria-invalid").ShouldBe("true");
    }

    // ---- the address is never in an address ---------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-008/US-3/S6")]
    [InlineData("Gedimino pr 1 Vilnius")]
    [InlineData("a&b=c#frag?x=1")]
    [InlineData("\"><script>alert(1)</script>")]
    [InlineData("Žemaitijos g. 5, Kaunas")]
    public async Task TheTypedAddress_IsInNoHrefAndNoFormAction_AndTheFormIsAPost(string address)
    {
        _http.User = User();
        GeocoderAnswers(PlaceSearchResult.Found([_antakalnis]));
        var cut = Render("?type=Found");

        await PostAddressAsync(cut, address);

        foreach (var anchor in cut.FindAll("a[href]"))
        {
            var href = anchor.GetAttribute("href")!;
            Uri.UnescapeDataString(href).ShouldNotContain(address);
            href.ShouldNotContain(Uri.EscapeDataString(address));
        }

        cut.FindAll("form").Where(f => f.GetAttribute("method")?.Equals("post", StringComparison.OrdinalIgnoreCase) == true)
            .ShouldAllBe(f => !f.HasAttribute("action"));
        cut.FindAll("form[method=get], form:not([method])").ShouldAllBe(f => f.QuerySelector("#placeQuery") == null);
        cut.FindAll("script").ShouldBeEmpty();
        cut.Find("input#placeQuery").GetAttribute("value").ShouldBe(address);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S6")]
    public void TheAddressBox_IsOutsideTheGetForm_SoItsTextCanNeverReachTheAddressBar()
    {
        _http.User = User();

        var cut = Render();

        cut.Find("#placeQuery").Closest("form")!.GetAttribute("method")!.ToLowerInvariant().ShouldBe("post");
        cut.Find("form#search-form").QuerySelector("#placeQuery").ShouldBeNull();
        cut.Find("form#search-form").GetAttribute("method")!.ToLowerInvariant().ShouldBe("get");
    }

    // ---- anonymous path ---------------------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-008/US-3/S2")]
    [InlineData("")]
    [InlineData("?lat=54.7&lon=25.3&radiusKm=5")]
    [InlineData("?q=Antakalnis&type=Lost")]
    [InlineData("?lat=north")]
    public void Anonymous_NeverGetsAPostFormOrAnEndpoint_AndTheGeocoderIsNeverAsked(string query)
    {
        var cut = Render(query);

        cut.FindAll("form[method=post]").ShouldBeEmpty();
        cut.FindAll("#placeQuery").ShouldBeEmpty();
        cut.FindAll("[data-place-search]").ShouldBeEmpty();
        cut.FindAll("input[name='__RequestVerificationToken']").ShouldBeEmpty();
        cut.Find("[data-location-picker]").HasAttribute("data-search-url").ShouldBeFalse();
        cut.Markup.ShouldNotContain("/places/search");
        cut.Find("[data-map-fallback]").TextContent.ShouldNotContain("address", Case.Insensitive);
        GeocoderWasAsked(Times.Never());
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S2")]
    public void Anonymous_StillGetsTheMapTheLocationButtonAndTheCoordinates()
    {
        var cut = Render();

        cut.FindAll("[data-map]").Count.ShouldBe(1);
        cut.FindAll("button[data-location-button]").Count.ShouldBe(1);
        cut.FindAll("input#lat, input#lon, input#radiusKm").Count.ShouldBe(3);
        cut.Find("button[form=search-form]").TextContent.ShouldBe(UiText.SearchNearButton);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S2")]
    public void AnAuthenticatedIdentityWithoutAName_IsStillSignedIn_ButAnEmptyPrincipalIsNot()
    {
        _http.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity());

        var cut = Render();

        cut.FindAll("form[method=post]").ShouldBeEmpty();
        cut.Find("[data-address-sign-in]").TextContent.ShouldStartWith("Sign in to search by address");
        GeocoderWasAsked(Times.Never());
    }

    // ---- the sign-in return address -----------------------------------------------------------------------------------------------------

    private static string ReturnTarget(IRenderedComponent<SearchListings> cut)
    {
        var href = cut.Find("[data-address-sign-in] a").GetAttribute("href")!;
        href.ShouldStartWith("/login?returnUrl=");
        return Uri.UnescapeDataString(href["/login?returnUrl=".Length..]);
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-3/S2")]
    [InlineData("", "/listings?page=1")]
    [InlineData("?type=Lost&species=Cat", "/listings?type=Lost&species=Cat&page=1")]
    [InlineData("?lat=54.693&lon=25.314&radiusKm=5", "/listings?lat=54.693&lon=25.314&radiusKm=5&sort=distance&page=1")]
    [InlineData("?q=a%26b%23c%20d&page=3", "/listings?q=a%26b%23c%20d&page=3")]
    [InlineData("?q=%C5%BDemaitija", "/listings?q=%C5%BDemaitija&page=1")]
    public void TheSignInLink_ReturnsToThisVerySearch_AndThePolicyAllowsIt(string query, string expected)
    {
        var cut = Render(query);

        var target = cut.Find("[data-address-sign-in] a").GetAttribute("href")!;
        target.ShouldBe("/login?returnUrl=" + Uri.EscapeDataString(expected));
        ReturnUrlPolicy.IsAllowed(ReturnTarget(cut)).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S2")]
    public void TheSignInLink_WithAnOversizedFilterText_NeverBecomesAnExternalTarget()
    {
        var cut = Render("?q=" + new string('x', 3000));

        var target = ReturnTarget(cut);

        ReturnUrlPolicy.Resolve(target).ShouldBeOneOf(target, ReturnUrlPolicy.DefaultPath);
        ReturnUrlPolicy.Resolve(target).ShouldStartWith("/");
        ReturnUrlPolicy.Resolve(target).ShouldNotStartWith("//");
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-3/S2")]
    [InlineData("?q=//evil.example/x")]
    [InlineData("?q=%5C%5Cevil")]
    [InlineData("?species=https://evil.example")]
    public void TheSignInLink_IsAlwaysAnInAppPath_WhateverTheQueryHolds(string query)
    {
        var cut = Render(query);

        var href = cut.Find("[data-address-sign-in] a").GetAttribute("href")!;
        href.ShouldStartWith("/login?returnUrl=%2Flistings%3F");
        Uri.IsWellFormedUriString(href, UriKind.Relative).ShouldBeTrue();
        ReturnUrlPolicy.Resolve(ReturnTarget(cut)).ShouldStartWith("/");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S2")]
    public void TheSignInLink_NeverCarriesAnAddressOrPageSize()
    {
        var cut = Render("?pageSize=50&placeQuery=Gedimino&PlaceFormPosted.PlaceQuery=Gedimino");

        ReturnTarget(cut).ShouldNotContain("Gedimino");
        ReturnTarget(cut).ShouldNotContain("pageSize");
    }

    // ---- "Find address" without JavaScript ----------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S6")]
    public void FindAddress_IsASubmitButtonOfThePostForm_WithAUniqueName()
    {
        _http.User = User();

        var cut = Render();

        var buttons = cut.FindAll("button[type=submit]").Select(b => b.TextContent.Trim()).ToArray();
        buttons.Count(t => t == "Find address").ShouldBe(1);

        // The filters button and the picker button submit the same GET form under different names; only the address button posts.
        buttons.Count(t => t == "Search").ShouldBe(1);
        buttons.Count(t => t == "Search near this place").ShouldBe(1);
        buttons.Distinct().Count().ShouldBe(buttons.Length);
        cut.Find("button[data-place-search]").Closest("form")!.GetAttribute("method")!.ToLowerInvariant().ShouldBe("post");
        cut.Find("[data-map-fallback]").TextContent.ShouldContain("press Find address");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S6")]
    public async Task FindAddress_KeepsEveryFilterInEverySuggestionLink_AndStartsOnPageOne()
    {
        _http.User = User();
        GeocoderAnswers(PlaceSearchResult.Found([_antakalnis, new PlaceSuggestion("Zverynas, Vilnius", "Zverynas", 54.70123, 25.26789)]));
        var cut = Render("?type=Found&species=Bird&from=2026-10-01&to=2026-10-20&q=grey%20parrot&radiusKm=25&page=3&lat=1&lon=2");

        await PostAddressAsync(cut, "Vilnius");

        var links = cut.FindAll("a.suggestion").Select(a => a.GetAttribute("href")!).ToArray();
        links.Length.ShouldBe(2);
        links[0].ShouldBe("/listings?type=Found&species=Bird&from=2026-10-01&to=2026-10-20&q=grey%20parrot&lat=54.693&lon=25.314&radiusKm=25&sort=distance&page=1");
        links[1].ShouldBe("/listings?type=Found&species=Bird&from=2026-10-01&to=2026-10-20&q=grey%20parrot&lat=54.701&lon=25.268&radiusKm=25&sort=distance&page=1");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S6")]
    public async Task FindAddress_AsksTheGeocoderOncePerPost_ForTheSignedInPersonOnly()
    {
        _http.User = User();
        GeocoderAnswers(PlaceSearchResult.Found([_antakalnis]));
        var cut = Render();

        await PostAddressAsync(cut, "Antakalnis");

        PlaceSearchMock.Verify(s => s.SearchAsync("Antakalnis", It.Is<string>(k => k.StartsWith("sub:", StringComparison.Ordinal)), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S6")]
    public async Task FindAddress_WithAnEmptyBox_ShowsTheFieldMessage_AndNoLinks()
    {
        _http.User = User();
        GeocoderAnswers(PlaceSearchResult.Invalid(PlaceQueryProblem.TooShort));
        var cut = Render("?type=Lost");

        await PostAddressAsync(cut, null);

        cut.FindAll("a.suggestion").ShouldBeEmpty();
        cut.Find("#placeQuery-error").TextContent.Trim().ShouldNotBeEmpty();
        cut.Find("details[data-search-place]").HasAttribute("open").ShouldBeTrue();
    }
}
