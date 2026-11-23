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
        cut.Find("a.hero-photo").GetAttribute("href").ShouldBe($"/listing-photos/{_listingId:D}/{chosen:D}/full");
        cut.Find("a.hero-photo img").GetAttribute("src").ShouldBe($"/listing-photos/{_listingId:D}/{chosen:D}/thumb");
        cut.Find("a.hero-photo source").GetAttribute("srcset").ShouldBe($"/listing-photos/{_listingId:D}/{chosen:D}/full");
        cut.Find("a.hero-photo source").GetAttribute("media").ShouldBe("(min-width: 48em)");
        cut.Find("a.hero-photo img").GetAttribute("alt").ShouldBe($"Photo {expected} of 3 of a found cat");
        cut.FindAll(".gallery a[aria-current]").Select(a => a.GetAttribute("href")).ShouldBe([$"/listings/{_listingId:D}?photo={expected}"]);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void Gallery_ThumbnailsLinkToThePageWithAPhotoNumber_AndAOnePhotoListingHasNoGallery()
    {
        var many = Render(Listing(photos: 3));
        many.FindAll(".gallery a").Select(a => a.GetAttribute("href")).ShouldBe(
            [$"/listings/{_listingId:D}?photo=1", $"/listings/{_listingId:D}?photo=2", $"/listings/{_listingId:D}?photo=3"]);

        var one = Render(Listing(photos: 1));
        one.FindAll(".gallery").ShouldBeEmpty();
        one.FindAll("a.hero-photo").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void NoPhotos_ShowTheHatchWithThePaw_InsideTheHeroSlot()
    {
        var cut = Render(Listing(photos: 0));

        cut.Find("div.hero-photo p.no-photo").TextContent.ShouldBe("No photo");
        cut.FindAll("img").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void PublicMarkup_HasNoDecimalCoordinates_AndNoMapAssets()
    {
        var cut = Render(Listing());

        DecimalCoordinate().IsMatch(cut.Markup).ShouldBeFalse(DecimalCoordinate().Match(cut.Markup).Value);
        cut.Markup.ShouldNotContain("Approximate location");
        cut.Markup.ToLowerInvariant().ShouldNotContain("leaflet");
        cut.FindAll("[data-map], script, link, iframe").ShouldBeEmpty();
        cut.Find(".key-facts").TextContent.ShouldContain("Near Vilnius, Antakalnis, within about 500 m");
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
    public void Band_HasThePlainBackLinkToTheListings()
    {
        var cut = Render(Listing());

        var back = cut.Find("p.crumb a.link-back");
        back.GetAttribute("href").ShouldBe("/listings");
        back.TextContent.ShouldBe("Back to listings");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S4")]
    public void Facts_NoKindOrAreaRows_ButTheDetailsStayInDivGroups()
    {
        var cut = Render(Listing());

        var terms = cut.FindAll(".details-more section[aria-label=Details] dt").Select(dt => dt.TextContent).ToArray();
        terms.ShouldBe(["Breed", "Colour and markings"]);
        cut.Markup.ShouldNotContain("<dt>Kind</dt>");
        cut.Markup.ShouldNotContain("<dt>Area</dt>");
        cut.FindAll("dl.facts > div > dt").Count.ShouldBe(2);
        cut.Find(".details-more h2.section-title-sm").TextContent.ShouldBe("Description");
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
        notice.ParentElement!.ClassList.ShouldContain("details-page");
        notice.NextElementSibling!.ClassList.ShouldContain("details-grid");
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
    public void States_Gone_IsASheetWithTheOneH1AndAButton()
    {
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Failed(new MainFailure(410, null, MainFailure.NoFieldErrors, null, null, null)));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}");

        var cut = Render<ListingDetails>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http).AddCascadingValue(State(Anonymous())));

        cut.FindAll("h1").Count.ShouldBe(1);
        cut.Find(".bleed-sheet .empty h1").TextContent.ShouldBe(UiText.ListingNoLongerActive);
        cut.Find(".bleed-sheet a.button").GetAttribute("href").ShouldBe("/");
        cut.Find(".bleed-sheet a.button").TextContent.ShouldBe("Go to the home page");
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
