using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Listings;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014 slice 3: the poster card, the search page layout, the filter chips and the states.</summary>
public sealed class SearchDesignTests : WebTestContext
{
    private static readonly Guid _photo = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    private static ListingSummaryWire Item(string type = "Lost", bool photo = true, bool sighting = false, double? km = null) => new()
    {
        Id = Guid.Parse("00000000-0000-0000-0000-000000000007"),
        Title = "Lost cat - Antakalnis",
        Type = type,
        Species = "Cat",
        AreaText = "Vilnius, Antakalnis",
        OccurredOn = new DateOnly(2026, 10, 14),
        ThumbnailPhotoId = photo ? _photo : null,
        SightingOnly = sighting,
        ApproxDistanceKm = km,
        CreatedAt = new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero),
    };

    private void Returns(int total, params ListingSummaryWire[] items) =>
        _main.Setup(m => m.SearchListingsAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Success(new ListingPageWire { Items = [.. items], Page = 1, PageSize = 20, Total = total }));

    private IRenderedComponent<SearchListings> RenderSearch(string query = "")
    {
        Services.AddSingleton(_main.Object);
        Services.GetRequiredService<NavigationManager>().NavigateTo("/listings" + query);
        return Render<SearchListings>(p => p.AddCascadingValue(_http));
    }

    [Theory]
    [Trait("AC", "FEAT-014/S3")]
    [InlineData("Lost", "search")]
    [InlineData("Found", "check")]
    public void Card_TypeBandHasTheWordTheColourClassAndTheIcon(string type, string icon)
    {
        var cut = Render<ListingCard>(p => p.Add(c => c.Item, Item(type)));

        var band = cut.Find($"span.badge-type-{type.ToLowerInvariant()}");
        band.TextContent.ShouldBe(type);
        band.QuerySelector("use")!.GetAttribute("href").ShouldBe($"/img/icons.svg#i-{icon}");
        cut.Find("li").ClassList.ShouldBe(["listing-row", "listing-card", "poster-card"]);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Card_PhotoIsALazyThumbnailWithEmptyAlt_AndTitleIsTheFirstLink()
    {
        var cut = Render<ListingCard>(p => p.Add(c => c.Item, Item()));

        var image = cut.Find(".card-photo img");
        image.GetAttribute("loading").ShouldBe("lazy");
        image.GetAttribute("alt").ShouldBe(string.Empty);
        image.GetAttribute("width").ShouldBe("480");
        image.GetAttribute("height").ShouldBe("330");
        cut.Find("a").ClassList.ShouldContain("card-title");
        cut.Find("a").GetAttribute("href").ShouldBe("/listings/00000000-0000-0000-0000-000000000007");
        cut.FindAll("a").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Card_NoPhoto_ShowsThePawAndTheWords_HiddenFromReaders()
    {
        var cut = Render<ListingCard>(p => p.Add(c => c.Item, Item(photo: false)));

        var none = cut.Find(".card-photo .no-photo");
        none.GetAttribute("aria-hidden").ShouldBe("true");
        none.TextContent.ShouldBe("No photo");
        cut.FindAll("img").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Card_AreaAndDateStayOneString_DistanceAndSightingAreOptional()
    {
        var plain = Render<ListingCard>(p => p.Add(c => c.Item, Item()));
        plain.Find("p.meta").TextContent.ShouldBe("Vilnius, Antakalnis, 14 October 2026");
        plain.FindAll("[data-distance]").ShouldBeEmpty();
        plain.FindAll("[data-sighting-label]").ShouldBeEmpty();

        var rich = Render<ListingCard>(p => p.Add(c => c.Item, Item(sighting: true, km: 2.14)));
        rich.Find("[data-distance]").TextContent.ShouldBe("About 2.1 km away");
        rich.Find("[data-sighting-label]").TextContent.ShouldBe(UiText.SightingLabel);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Search_HasTheBandWithTheOneH1_AndTheGridOfPosters()
    {
        Returns(2, Item(), Item("Found"));

        var cut = RenderSearch();

        cut.FindAll("h1").Count.ShouldBe(1);
        cut.Find("h1.page-title").TextContent.ShouldBe("Browse listings");
        cut.Find("ul.listing-list.listing-grid").Children.Length.ShouldBe(2);
        cut.Find("nav.pager").GetAttribute("aria-label").ShouldBe("Pages");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Search_FiltersDisclosureComesFirst_AndClearFiltersIsATertiaryButton()
    {
        Returns(0);

        var cut = RenderSearch();

        var first = cut.Find("details");
        first.ClassList.ShouldContain("tool");
        first.QuerySelector("summary")!.TextContent.ShouldBe("Filters");
        first.QuerySelector("a.button.tertiary")!.GetAttribute("href").ShouldBe("/listings");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Search_Coordinates_AreOpenInTheServerMarkup_InsideTheFieldset_AndRadiusIsOutsideThem()
    {
        Returns(0);

        var cut = RenderSearch();

        var coords = cut.Find("details.coords[data-coords]");
        coords.HasAttribute("open").ShouldBeTrue();
        coords.QuerySelector("input#lat")!.GetAttribute("form").ShouldBe("search-form");
        coords.QuerySelector("input#lon")!.GetAttribute("form").ShouldBe("search-form");
        coords.QuerySelector("input#radiusKm").ShouldBeNull();
        cut.Find("fieldset").QuerySelector("input#radiusKm").ShouldNotBeNull();
        cut.Find("fieldset legend").TextContent.ShouldBe("Search point");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Chips_OnePerActiveFilter_EachLinkDropsOnlyItsOwnValue()
    {
        Returns(1, Item());

        var cut = RenderSearch("?type=Lost&species=Dog&from=2026-10-01&to=2026-11-03&q=cat&page=2");

        var chips = cut.FindAll("ul.chips[aria-label='Active filters'] a.chip");
        chips.Select(c => c.TextContent).ShouldBe(
            ["Lost remove filter", "Dog remove filter", "From 1 October 2026 remove filter", "To 3 November 2026 remove filter", "\"cat\" remove filter"]);
        chips.Select(c => c.GetAttribute("href")).ShouldBe(
        [
            "/listings?species=Dog&from=2026-10-01&to=2026-11-03&q=cat&page=1",
            "/listings?type=Lost&from=2026-10-01&to=2026-11-03&q=cat&page=1",
            "/listings?type=Lost&species=Dog&to=2026-11-03&q=cat&page=1",
            "/listings?type=Lost&species=Dog&from=2026-10-01&q=cat&page=1",
            "/listings?type=Lost&species=Dog&from=2026-10-01&to=2026-11-03&page=1",
        ]);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Chips_NoChipRowWithoutFilters()
    {
        Returns(1, Item());

        var cut = RenderSearch();

        cut.FindAll("ul.chips").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Chips_ThePointIsOneChip_ClearsAllThreeValues_AndNeverShowsNumbers()
    {
        Returns(1, Item());

        var cut = RenderSearch("?lat=54.7233&lon=25.3327&radiusKm=10&species=Cat");

        var chips = cut.FindAll("a.chip");
        chips.Count.ShouldBe(2);
        var point = chips.Single(c => c.TextContent.StartsWith("Within", StringComparison.Ordinal));
        point.TextContent.ShouldBe("Within 10 km of the chosen point remove filter");
        point.GetAttribute("href").ShouldBe("/listings?species=Cat&page=1");
        foreach (var chip in chips)
        {
            chip.TextContent.ShouldNotContain("54.7");
            chip.TextContent.ShouldNotContain("25.3");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Chips_WordsAreEncodedByRazor()
    {
        Returns(1, Item());

        var cut = RenderSearch("?q=%3Cb%3Ebold%3C%2Fb%3E");

        cut.FindAll("ul.chips b").ShouldBeEmpty();
        cut.Find("a.chip").TextContent.ShouldContain("<b>bold</b>");
        cut.Find("a.chip").GetAttribute("href").ShouldBe("/listings?page=1");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void States_NoResults_IsAnEmptyBlockWithIconAndAButton()
    {
        Returns(0);

        var cut = RenderSearch("?species=Bird");

        var empty = cut.Find("div.empty");
        empty.QuerySelector("svg")!.GetAttribute("aria-hidden").ShouldBe("true");
        empty.QuerySelector("p.empty-title[data-no-results]").ShouldNotBeNull();
        empty.QuerySelector("a.button.secondary")!.GetAttribute("href").ShouldBe("/listings");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void States_PastTheEnd_OffersTheFirstPage()
    {
        _main.Setup(m => m.SearchListingsAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Success(new ListingPageWire { Items = [], Page = 9, PageSize = 20, Total = 30 }));

        var cut = RenderSearch("?page=9");

        cut.Find("div.empty p[data-no-more]").TextContent.ShouldBe("No more results.");
        cut.Find("div.empty a.button.secondary[rel=first]").TextContent.ShouldBe("First page");
    }

    [Theory]
    [Trait("AC", "FEAT-014/S3")]
    [InlineData(503, "notice-error")]
    [InlineData(429, "notice-warn")]
    public void States_RefusedSearch_UsesTheNoticeVariantAndKeepsItsHook(int status, string expectedClass)
    {
        var failure = status == 429
            ? new MainFailure(429, null, MainFailure.NoFieldErrors, TimeSpan.FromSeconds(30), null, null)
            : MainFailure.Unavailable(MainUnavailableReason.Timeout);
        _main.Setup(m => m.SearchListingsAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Failed(failure));

        var cut = RenderSearch();

        var message = cut.Find("p.notice[role=alert][data-search-message]");
        message.ClassList.ShouldContain(expectedClass);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void PickerScript_FoldsTheCoordinatesAwayOnlyWhenTheMapRuns_AndNeverOverAnInvalidField()
    {
        var code = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "js", "location-picker.js"));

        code.ShouldContain("root.querySelectorAll('details[data-coords]')");
        code.ShouldContain("if (!coords.querySelector('[aria-invalid=\"true\"]'))");
        code.ShouldContain("coords.open = false;");
        code.IndexOf("createMap(root, mapElement", StringComparison.Ordinal).ShouldBeLessThan(code.IndexOf("coords.open = false;", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Chips_HelpersNeverKeepASortByDistanceWithoutAPoint()
    {
        var request = new SearchListingsRequest(Latitude: 54.7, Longitude: 25.3, RadiusKm: 5, Sort: "distance", Type: "Lost", Page: 3);

        request.WithoutPoint().ShouldBe(new SearchListingsRequest(Type: "Lost"));
        request.WithoutType().Page.ShouldBe(1);
    }
}
