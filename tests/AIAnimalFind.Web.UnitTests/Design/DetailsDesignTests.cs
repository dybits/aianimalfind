using System.Text.RegularExpressions;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Contact;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014 slice 4: the listing details page in the poster layout, the photo choice, words instead of coordinates, the panel.</summary>
public sealed partial class DetailsDesignTests : WebTestContext
{
    private static readonly Guid _listingId = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _photoA = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");
    private static readonly Guid _photoB = Guid.Parse("b4e0f2d5-8c63-4a19-9f74-2d1e6b0c3f58");
    private static readonly Guid _photoC = Guid.Parse("c5f10306-9d74-4b2a-80a5-3e2f7c1d4a69");

    [GeneratedRegex(@"\d{2}\.\d{3,}")]
    private static partial Regex DecimalCoordinate();

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public DetailsDesignTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        MainClientDefaults.NoMatches(_main);
        _main.Setup(m => m.GetContactEligibilityAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ContactEligibilityWire>.Success(new ContactEligibilityWire { State = "Available" }));
    }

    private static ListingDetailsWire Listing(string type = "Found", int photos = 3, bool author = false, bool staff = false, string status = "Active") => new()
    {
        Id = _listingId,
        Title = type == "Found" ? "Found cat - Antakalnis" : "Lost cat - Antakalnis",
        Type = type,
        Species = "Cat",
        Status = status,
        AreaText = "Vilnius, Antakalnis",
        ApproximateLocation = new ApproximateLocationWire(54.7233, 25.3327, 500),
        OccurredOn = new DateOnly(2026, 10, 14),
        Description = "Friendly",
        Breed = "Mixed",
        Colour = "Grey",
        Photos = [.. new[] { new PhotoWire(_photoA, 0), new PhotoWire(_photoB, 1), new PhotoWire(_photoC, 2) }.Take(photos)],
        Viewer = new ViewerWire(author, staff),
        ExactLocation = author || staff ? new ExactLocationWire(54.723412, 25.332198) : null,
    };

    private IRenderedComponent<ListingDetails> Render(ListingDetailsWire listing, string query = "", bool signedIn = false)
    {
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(listing));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}{query}");
        var principal = signedIn ? User() : Anonymous();
        return Render<ListingDetails>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http).AddCascadingValue(State(principal)));
    }

    [Theory]
    [Trait("AC", "FEAT-014/S4")]
    [InlineData("", 1)]
    [InlineData("?photo=2", 2)]
    [InlineData("?photo=3", 3)]
    [InlineData("?photo=99", 1)]
    [InlineData("?photo=0", 1)]
    [InlineData("?photo=-1", 1)]
    [InlineData("?photo=x", 1)]
    [InlineData("?photo=2abc", 1)]
    public void Photo_QueryChoosesTheHero_AnythingOutOfRangeMeansTheFirst(string query, int expected)
    {
        var cut = Render(Listing(), query);

        var ids = new[] { _photoA, _photoB, _photoC };
        var chosen = ids[expected - 1];
        cut.Find("a.print-big").GetAttribute("href").ShouldBe($"/listing-photos/{_listingId:D}/{chosen:D}/full");
        cut.Find("a.print-big img").GetAttribute("src").ShouldBe($"/listing-photos/{_listingId:D}/{chosen:D}/thumb");
        cut.Find("a.print-big source").GetAttribute("srcset").ShouldBe($"/listing-photos/{_listingId:D}/{chosen:D}/full");
        cut.Find("a.print-big source").GetAttribute("media").ShouldBe("(min-width: 48em)");
        cut.Find("a.print-big img").GetAttribute("alt").ShouldBe($"Photo {expected} of 3 of a found cat");
        cut.Find("a.print-big img").GetAttribute("fetchpriority").ShouldBe("high");

        // The small prints are the OTHER photos in their order, each with its own ?photo=n; none of them is marked as current.
        var others = Enumerable.Range(1, 3).Where(n => n != expected).Select(n => $"/listings/{_listingId:D}?photo={n}").ToArray();
        cut.FindAll("a.print-small").Select(a => a.GetAttribute("href")).ShouldBe(others);
        cut.FindAll("a.print-small img").ShouldAllBe(img => img.GetAttribute("loading") == "lazy");
        cut.FindAll("[aria-current]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void SmallPrints_LinkToTheirOwnPhotoNumber_AndAOnePhotoListingHasNone()
    {
        var many = Render(Listing(photos: 3));
        many.FindAll("a.print-small").Select(a => a.GetAttribute("href")).ShouldBe(
            [$"/listings/{_listingId:D}?photo=2", $"/listings/{_listingId:D}?photo=3"]);
        many.Find("a.print-small").ClassList.ShouldContain("print-a");
        many.FindAll("a.print-small")[1].ClassList.ShouldContain("print-b");

        var one = Render(Listing(photos: 1));
        one.FindAll(".print-small").ShouldBeEmpty();
        one.FindAll("a.print-big").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void NoPhotos_ShowTheHatchWithThePaw_InsideTheLargePrint()
    {
        var cut = Render(Listing(photos: 0));

        cut.Find("div.print-big p.no-photo").TextContent.ShouldBe("No photo");
        cut.FindAll("img").ShouldBeEmpty();
        cut.FindAll(".print-small").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void PublicMarkup_HasDecimalsOnlyInTheMapElement_AndTheyAreThePublicPoint()
    {
        var cut = Render(Listing());

        // FEAT-035: the map element carries the PUBLIC point; with it removed the old rule still finds nothing.
        var map = cut.Find("[data-listing-map]");
        map.GetAttribute("data-latitude").ShouldBe("54.7233");
        map.GetAttribute("data-longitude").ShouldBe("25.3327");
        map.GetAttribute("data-radius-metres").ShouldBe("500");
        map.HasAttribute("hidden").ShouldBeTrue();
        var markup = Regex.Replace(cut.Markup, "<div class=\"map-el\"[^>]*></div>", string.Empty);
        DecimalCoordinate().IsMatch(markup).ShouldBeFalse(DecimalCoordinate().Match(markup).Value);
        cut.Markup.ShouldNotContain("54.7234");
        cut.Markup.ShouldNotContain("25.3321");
        cut.FindAll("script, link, iframe").ShouldBeEmpty();
        cut.Find(".key-facts").TextContent.ShouldContain("Near Vilnius, Antakalnis, within about 500 m");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-2")]
    public void MapElement_StaysThePublicPoint_ForTheAuthorAndStaff()
    {
        foreach (var listing in new[] { Listing(author: true), Listing(staff: true) })
        {
            var map = Render(listing, signedIn: true).Find("[data-listing-map]");
            map.GetAttribute("data-latitude").ShouldBe("54.7233");
            map.GetAttribute("data-longitude").ShouldBe("25.3327");
            map.OuterHtml.ShouldNotContain("54.7234");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-2")]
    public void MapElement_IsAbsentWhenTheMapIsSwitchedOff_AndTheTextStays()
    {
        SetMap(enabled: false);

        var cut = Render(Listing());

        cut.FindAll("[data-listing-map]").ShouldBeEmpty();
        cut.Find(".note-map h2").TextContent.ShouldBe("Found in this area");
        cut.Find(".note-map .hint").TextContent.ShouldContain("The exact place is not public.");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void WithoutAnApproximateLocation_TheAreaStandsAlone()
    {
        var listing = new ListingDetailsWire
        {
            Id = _listingId,
            Title = "t",
            Type = "Lost",
            Species = "Dog",
            Status = "Active",
            AreaText = "Vilnius",
            Photos = [],
            ApproximateLocation = null,
        };

        Render(listing).Find(".key-facts").TextContent.ShouldContain("Near Vilnius");
        Render(listing).Find(".key-facts").TextContent.ShouldNotContain("within about");
    }

    [Theory]
    [Trait("AC", "FEAT-014/S4")]
    [InlineData("Lost", "poster-lost", "Lost on", "search")]
    [InlineData("Found", "poster-found", "Found on", "check")]
    public void Panel_ShowsTheWordTheDateAndTheAreaInWords(string type, string wordClass, string dateLabel, string icon)
    {
        var cut = Render(Listing(type));

        var word = cut.Find("aside.details-panel p.poster-word");
        word.ClassList.ShouldContain(wordClass);
        word.TextContent.ShouldBe(type);
        word.QuerySelector("use")!.GetAttribute("href").ShouldBe($"/img/icons.svg#i-{icon}");
        cut.FindAll("h1").Count.ShouldBe(1);
        cut.Find(".details-panel h1").TextContent.ShouldBe(Listing(type).Title);
        var facts = cut.FindAll("ul.key-facts li").Select(li => li.TextContent).ToArray();
        facts[0].ShouldBe($"{dateLabel}14 October 2026");
        facts[1].ShouldBe("Approximate areaNear Vilnius, Antakalnis, within about 500 m");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void Page_DoesNotDrawTheBackStrip_TheLayoutDoes()
    {
        var cut = Render(Listing());

        cut.FindAll("p.crumb, a.link-back").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void Facts_NoKindOrAreaRows_ButTheDetailsStayInDivGroups()
    {
        var cut = Render(Listing());

        var terms = cut.FindAll("section[aria-label=Details] dt").Select(dt => dt.TextContent).ToArray();
        terms.ShouldBe(["Breed", "Colour and markings"]);
        cut.Markup.ShouldNotContain("<dt>Kind</dt>");
        cut.Markup.ShouldNotContain("<dt>Area</dt>");
        cut.FindAll("dl.facts > div > dt").Count.ShouldBe(2);
        cut.Find("section[aria-label=Description] h2").TextContent.ShouldBe("Description");
        cut.Find(".description").TextContent.ShouldBe("Friendly");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void Author_NoticeAndActionsAreInThePanel_StaffNoticeIsAboveTheGrid()
    {
        var author = Render(Listing(author: true), signedIn: true);
        author.Find(".details-panel .notice").TextContent.ShouldContain("This is your listing");
        author.Find(".details-panel [data-author-actions]").ShouldNotBeNull();
        author.FindAll("[data-contact-section]").ShouldBeEmpty();

        var staff = Render(Listing(staff: true), signedIn: true);
        var notice = staff.Find("[data-staff-notice]");
        notice.ParentElement!.ClassList.ShouldContain("board-page");
        notice.NextElementSibling!.ClassList.ShouldContain("board-grid");
        staff.Find("section[aria-label='Staff only'] [data-exact-location]").TextContent.ShouldBe("54.723412, 25.332198");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void ClosedAndRemoved_StatusLinesAreNotices_AndTheWordKeepsTheType()
    {
        var closed = Render(Listing("Lost", author: true, status: "Closed"), signedIn: true);
        closed.Markup.ShouldContain("Status: Closed");
        closed.Find("p.poster-word").TextContent.ShouldBe("Lost");
        closed.FindAll("p.notice").Any(p => p.TextContent.StartsWith("Status: Closed", StringComparison.Ordinal)).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void ContactBlock_LivesInThePanel_WithTheBigButtonAndAHiddenHeading()
    {
        var cut = Render(Listing(), signedIn: true);

        var block = cut.Find(".details-panel [data-contact-section]");
        block.QuerySelector("h2")!.ClassList.ShouldContain("visually-hidden");
        var button = block.QuerySelector("a[data-contact-button]")!;
        button.ClassList.ShouldBe(["button", "button-block", "button-lg"]);
        cut.Find("p.report-link a").TextContent.ShouldBe("Report listing");
        cut.Find("p.report-link a svg").GetAttribute("aria-hidden").ShouldBe("true");
    }

    [Theory]
    [Trait("AC", "FEAT-014/S4")]
    [InlineData("RequestOpen", "notice-ok")]
    [InlineData("CoolDown", "notice-warn")]
    [InlineData("DailyLimit", "notice-warn")]
    [InlineData("EmailNotVerified", "notice-warn")]
    [InlineData("NotContactable", "")]
    public void ContactMessages_AreNoticesWithTheirHooksAndTextKept(string state, string expectedClass)
    {
        _main.Setup(m => m.GetContactEligibilityAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ContactEligibilityWire>.Success(new ContactEligibilityWire { State = state, DailyLimit = 3, AvailableAgainAt = new DateTimeOffset(2026, 10, 20, 8, 0, 0, TimeSpan.Zero) }));

        var cut = Render(Listing(), signedIn: true);

        var message = cut.Find($"p[data-contact-state={state}]");
        message.ClassList.ShouldContain("notice");
        if (expectedClass.Length > 0)
        {
            message.ClassList.ShouldContain(expectedClass);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void ContactUnavailable_IsAnErrorNotice()
    {
        _main.Setup(m => m.GetContactEligibilityAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ContactEligibilityWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout)));

        Render(Listing(), signedIn: true).Find("p[data-contact-state=Unavailable]").ClassList.ShouldContain("notice-error");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void States_Gone_IsTheCatSceneWithTheOneH1AndTwoButtons()
    {
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Failed(new MainFailure(410, null, MainFailure.NoFieldErrors, null, null, null)));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}");

        var cut = Render<ListingDetails>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http).AddCascadingValue(State(Anonymous())));

        cut.FindAll("h1").Count.ShouldBe(1);
        cut.Find(".lost-stage h1").TextContent.ShouldBe(UiText.ListingNoLongerActive);
        cut.Find(".lost-stage p").TextContent.ShouldBe(UiText.ListingGoneLead);
        cut.FindAll(".lost-btns a.button").Select(a => (a.GetAttribute("href"), a.TextContent)).ShouldBe([("/listings", "Browse listings"), ("/", "Go to the home page")]);
    }

    [Theory]
    [Trait("AC", "FEAT-014/S4")]
    [InlineData(503, "notice-error")]
    [InlineData(429, "notice-warn")]
    public void States_UnavailableAndThrottled_UseTheNoticeVariant(int status, string expectedClass)
    {
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Failed(status == 429
                ? new MainFailure(429, null, MainFailure.NoFieldErrors, null, null, null)
                : MainFailure.Unavailable(MainUnavailableReason.Timeout)));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}");

        var cut = Render<ListingDetails>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http).AddCascadingValue(State(Anonymous())));

        cut.Find("h1").TextContent.ShouldBe("Listing");
        cut.Find("p.notice").ClassList.ShouldContain(expectedClass);
    }
}
