using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014 slices 3 and 4, QA round: odd <c>?photo=</c> values and the edges of the filter chips.</summary>
public sealed class QaDetailsSearchGapTests : WebTestContext
{
    private static readonly Guid _listingId = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid[] _photoIds =
    [
        Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47"),
        Guid.Parse("b4e0f2d5-8c63-4a19-9f74-2d1e6b0c3f58"),
        Guid.Parse("c5f10306-9d74-4b2a-80a5-3e2f7c1d4a69"),
    ];

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public QaDetailsSearchGapTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _main.Setup(m => m.GetContactEligibilityAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ContactEligibilityWire>.Success(new ContactEligibilityWire { State = "Available" }));
    }

    private IRenderedComponent<ListingDetails> RenderDetails(int photos, string query)
    {
        var listing = new ListingDetailsWire
        {
            Id = _listingId,
            Title = "Found cat - Antakalnis",
            Type = "Found",
            Species = "Cat",
            Status = "Active",
            AreaText = "Vilnius, Antakalnis",
            ApproximateLocation = new ApproximateLocationWire(54.7233, 25.3327, 500),
            OccurredOn = new DateOnly(2026, 10, 14),
            Photos = [.. _photoIds.Take(photos).Select((id, index) => new PhotoWire(id, index))],
            Viewer = new ViewerWire(false, false),
        };
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(listing));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}{query}");
        return Render<ListingDetails>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http).AddCascadingValue(State(Anonymous())));
    }

    private static string FullOf(int number) => $"/listing-photos/{_listingId:D}/{_photoIds[number - 1]:D}/full";

    // ---- ?photo= with odd values (the page reads a number in range, anything else is photo 1)

    [Theory]
    [Trait("AC", "FEAT-014/S4")]
    [InlineData("?photo=", 1)]
    [InlineData("?photo", 1)]
    [InlineData("?photo=%2B2", 1)]
    [InlineData("?photo=%202", 1)]
    [InlineData("?photo=2%20", 1)]
    [InlineData("?photo=2.0", 1)]
    [InlineData("?photo=2,0", 1)]
    [InlineData("?photo=1e1", 1)]
    [InlineData("?photo=0x2", 1)]
    [InlineData("?photo=%D9%A2", 1)]
    [InlineData("?photo=%EF%BC%92", 1)]
    [InlineData("?photo=99999999999999999999", 1)]
    [InlineData("?photo=2147483648", 1)]
    [InlineData("?photo=-2", 1)]
    [InlineData("?photo=%3Cscript%3Ealert(1)%3C%2Fscript%3E", 1)]
    [InlineData("?photo=0002", 2)]
    [InlineData("?photo=3&other=1", 3)]
    [InlineData("?PHOTO=3", 3)]
    public void Photo_OddValues_NeverBreakThePage_AndNeverPickAWrongPhoto(string query, int expected)
    {
        var cut = RenderDetails(3, query);

        cut.Find("a.hero-photo").GetAttribute("href").ShouldBe(FullOf(expected));
        cut.FindAll(".gallery a[aria-current]").Count.ShouldBe(1);
        cut.FindAll("script").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("alert(1)");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void Photo_RepeatedParameter_PicksOneValidPhoto()
    {
        var cut = RenderDetails(3, "?photo=2&photo=3");

        var href = cut.Find("a.hero-photo").GetAttribute("href");
        new[] { FullOf(2), FullOf(3) }.ShouldContain(href);
        cut.FindAll(".gallery a[aria-current]").Count.ShouldBe(1);
    }

    [Theory]
    [Trait("AC", "FEAT-014/S4")]
    [InlineData(1, "?photo=2")]
    [InlineData(1, "?photo=0")]
    [InlineData(2, "?photo=3")]
    [InlineData(2, "?photo=2")]
    public void Photo_NumberBeyondTheCount_FallsBackToTheFirst_OrTheLastValid(int photos, string query)
    {
        var cut = RenderDetails(photos, query);

        var requested = int.Parse(query[(query.IndexOf('=') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
        var expected = requested >= 1 && requested <= photos ? requested : 1;
        cut.Find("a.hero-photo").GetAttribute("href").ShouldBe(FullOf(expected));
        cut.FindAll(".gallery").Count.ShouldBe(photos > 1 ? 1 : 0);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void Photo_NoPhotosAndAPhotoNumber_ShowsThePlaceholderWithoutFailing()
    {
        var cut = RenderDetails(0, "?photo=2");

        cut.Find("div.hero-photo p.no-photo").ShouldNotBeNull();
        cut.FindAll("a.hero-photo").ShouldBeEmpty();
        cut.FindAll(".gallery").ShouldBeEmpty();
    }

    // ---- filter chips

    private static ListingSummaryWire Item() => new()
    {
        Id = Guid.Parse("00000000-0000-0000-0000-000000000007"),
        Title = "Lost cat",
        Type = "Lost",
        Species = "Cat",
        AreaText = "Vilnius",
        OccurredOn = new DateOnly(2026, 10, 14),
    };

    private IRenderedComponent<SearchListings> RenderSearch(string query)
    {
        _main.Setup(m => m.SearchListingsAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Success(new ListingPageWire { Items = [Item()], Page = 1, PageSize = 20, Total = 1 }));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/listings" + query);
        return Render<SearchListings>(p => p.AddCascadingValue(_http));
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Chips_DroppingAValue_KeepsThePointTheRadiusAndTheSortOfTheOthers()
    {
        var cut = RenderSearch("?type=Lost&species=Cat&lat=54.7233&lon=25.3327&radiusKm=10&sort=distance&page=3");

        var hrefs = cut.FindAll("a.chip").ToDictionary(c => c.TextContent.Split(" remove")[0], c => c.GetAttribute("href"));

        hrefs["Lost"].ShouldBe("/listings?species=Cat&lat=54.7233&lon=25.3327&radiusKm=10&sort=distance&page=1");
        hrefs["Cat"].ShouldBe("/listings?type=Lost&lat=54.7233&lon=25.3327&radiusKm=10&sort=distance&page=1");
        hrefs["Within 10 km of the chosen point"].ShouldBe("/listings?type=Lost&species=Cat&page=1");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Chips_DroppingThePoint_KeepsTheNewestSortOrder()
    {
        var cut = RenderSearch("?lat=54.7&lon=25.3&radiusKm=5&sort=newest&type=Found");

        var point = cut.FindAll("a.chip").Single(c => c.TextContent.StartsWith("Within", StringComparison.Ordinal));

        point.GetAttribute("href").ShouldBe("/listings?type=Found&sort=newest&page=1");
    }

    [Theory]
    [Trait("AC", "FEAT-014/S3")]
    [InlineData("?radiusKm=2.5", "Within 2.5 km of the chosen point")]
    [InlineData("?lat=54.7&lon=25.3", "Within 10 km of the chosen point")]
    [InlineData("?lat=54.7&lon=25.3&radiusKm=0.5", "Within 0.5 km of the chosen point")]
    public void Chips_APartialPoint_StillNeverShowsAnAddressOrNumbersOtherThanTheRadius(string query, string expected)
    {
        var cut = RenderSearch(query);

        var chip = cut.Find("a.chip");
        chip.TextContent.ShouldBe(expected + " remove filter");
        chip.TextContent.ShouldNotContain("54.7");
        chip.TextContent.ShouldNotContain("25.3");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Chips_UnicodeAndSpecialWords_AreShownAsTypedAndEscapedInTheLink()
    {
        var cut = RenderSearch("?q=" + Uri.EscapeDataString("кот & собака #1 \"рыжий\" 🐈"));

        var chip = cut.Find("a.chip");
        chip.TextContent.ShouldBe("\"кот & собака #1 \"рыжий\" 🐈\" remove filter");
        var href = chip.GetAttribute("href")!;
        href.ShouldBe("/listings?page=1");
        cut.FindAll("ul.chips li").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Chips_AnotherChipLink_EscapesTheWordsItKeeps()
    {
        var cut = RenderSearch("?type=Lost&q=" + Uri.EscapeDataString("a&b=c #d"));

        var type = cut.FindAll("a.chip").Single(c => c.TextContent.StartsWith("Lost", StringComparison.Ordinal));

        type.GetAttribute("href").ShouldBe("/listings?q=a%26b%3Dc%20%23d&page=1");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Chips_ManyFiltersAtOnce_GiveSixChips_EachRemovableAlone()
    {
        var cut = RenderSearch("?type=Found&species=Dog&from=2026-01-02&to=2026-03-04&q=brown&lat=54.7&lon=25.3&radiusKm=3");

        var chips = cut.FindAll("ul.chips a.chip");

        chips.Count.ShouldBe(6);
        chips.Select(c => c.GetAttribute("href")).Distinct().Count().ShouldBe(6);
        chips.ShouldAllBe(c => c.GetAttribute("href")!.EndsWith("page=1", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-014/S3")]
    public void Chips_AllHaveAnAccessibleRemoveWord_AndAHiddenIcon()
    {
        var cut = RenderSearch("?type=Lost");

        var chip = cut.Find("a.chip");
        chip.QuerySelector("span.visually-hidden")!.TextContent.ShouldBe("remove filter");
        chip.QuerySelector("svg")!.GetAttribute("aria-hidden").ShouldBe("true");
        cut.Find("ul.chips").GetAttribute("aria-label").ShouldBe("Active filters");
    }
}
