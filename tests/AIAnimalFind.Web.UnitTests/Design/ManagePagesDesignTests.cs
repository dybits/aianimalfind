using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Account;
using AIAnimalFind.Web.Components.Contact;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.Components.Pages.My;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014 slice 11: the account page, the list rows, the contact cards and the manage pages.</summary>
public sealed class ManagePagesDesignTests : WebTestContext
{
    private static readonly Guid _listing = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _photo = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public ManagePagesDesignTests()
    {
        _main.Setup(m => m.GetEmailPreferencesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<EmailPreferencesWire>.Success(new EmailPreferencesWire()));
        _main.Setup(m => m.GetEmailPreferencesForAccountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<EmailPreferencesWire>.Success(new EmailPreferencesWire()));
        _main.Setup(m => m.GetMyListingsForAccountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<MyListingsWire>.Success(new MyListingsWire { Items = [] }));
        _main.Setup(m => m.GetContactRequestsAsync("received", 1, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ContactRequestPageWire>.Success(new ContactRequestPageWire { Items = [] }));
        _main.Setup(m => m.GetReceivedRequestsForAccountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ContactRequestPageWire>.Success(new ContactRequestPageWire { Items = [] }));
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
    }

    private static string Css() => File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css")).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static MyListingWire Row(string status = "Active", Guid? thumbnail = null) => new()
    {
        Id = _listing,
        Title = "Lost dog - Zverynas",
        Type = "Lost",
        Species = "Dog",
        Status = status,
        AreaText = "Vilnius, Zverynas",
        OccurredOn = new DateOnly(2026, 10, 12),
        ThumbnailPhotoId = thumbnail,
    };

    private IRenderedComponent<MyListings> RenderMine(MyListingsWire list, string uri = "/my/listings")
    {
        _main.Setup(m => m.GetMyListingsAsync(It.IsAny<int>(), 20, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<MyListingsWire>.Success(list));
        Services.GetRequiredService<NavigationManager>().NavigateTo(uri);
        return Render<MyListings>(p => p.AddCascadingValue(_http));
    }

    [Fact]
    [Trait("AC", "FEAT-014/S11")]
    public void Account_ShowsTheTagCardAndLinks_AndTheDeleteLinkComesLast()
    {
        var cut = Render<Account>(p => p.AddCascadingValue(State(User("a-very-long-address-that-must-wrap@example-long-domain.example.com"))));

        cut.FindAll("h1").Count.ShouldBe(1);
        cut.FindAll("ul.link-tiles").ShouldBeEmpty();
        var card = cut.FindAll(".ac-tag a");
        card.Select(a => a.GetAttribute("href")).ShouldBe(["/account/email-verification", "/my/listings", "/my/contact-requests", "/listings/new"]);
        card.Select(a => a.TextContent.Trim()).ShouldBe(["E-mail not verified", "On the board", "To answer", "New listing"]);
        var delete = cut.Find("a.danger-link[data-delete-account]");
        delete.GetAttribute("href").ShouldBe("/account/delete");
        // The card comes first, then the sheets; the match e-mail sheet is followed only by the destructive link, which stays the last thing on the page.
        cut.Find(".ac-desk").FirstElementChild!.ClassList.ShouldContain("ac-tag");
        cut.Find("section[data-match-emails]").NextElementSibling!.QuerySelector("a")!.ClassList.ShouldContain("danger-link");
        cut.Find(".ac-right").LastElementChild!.QuerySelector("a")!.HasAttribute("data-delete-account").ShouldBeTrue();
        Css().ShouldContain(".page > h1 {\n  overflow-wrap: anywhere;");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S11")]
    public void MyListings_Posters_HaveAPhotoOrAPlaceholder_ATitleLinkAndSmallButtons()
    {
        var cut = RenderMine(new MyListingsWire { Items = [Row(thumbnail: _photo), Row()], Page = 1, PageSize = 20, Total = 2 });

        cut.Find("ul.listing-grid.my-grid").ShouldNotBeNull();
        var rows = cut.FindAll("li.my-card");
        rows[0].QuerySelector(".card-photo img")!.GetAttribute("src").ShouldBe($"/listing-photos/{_listing:D}/{_photo:D}/thumb");
        rows[1].QuerySelector(".card-photo img").ShouldBeNull();
        rows[1].QuerySelector(".card-photo .no-photo svg").ShouldNotBeNull();
        rows[1].QuerySelector(".card-photo .no-photo")!.TextContent.ShouldBe("No photo");
        rows[0].QuerySelector("a.card-title")!.TextContent.ShouldBe("Lost dog - Zverynas");
        rows[0].QuerySelectorAll(".my-actions a.button.button-sm.secondary").Select(a => a.TextContent).ShouldBe(["Edit", "Close"]);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S11")]
    public void MyListings_Empty_IsAnEmptyBlockWithBothButtons_FoundAsAccent()
    {
        var cut = RenderMine(new MyListingsWire { Items = [], Page = 1, PageSize = 20, Total = 0 });

        var empty = cut.Find("div.empty");
        empty.QuerySelector("p.empty-title")!.TextContent.ShouldBe("You have no listings yet");
        empty.QuerySelector("a.button[href='/listings/new?type=lost']")!.ClassList.ShouldNotContain("accent");
        empty.QuerySelector("a.button.accent[href='/listings/new?type=found']")!.TextContent.ShouldBe("I found a pet");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S11")]
    public void MyListings_Pager_IsTwoSecondaryButtons()
    {
        var cut = RenderMine(new MyListingsWire { Items = [Row()], Page = 2, PageSize = 20, Total = 45 }, "/my/listings?page=2");

        var pager = cut.Find("nav.pager[aria-label=Pages]");
        pager.QuerySelectorAll("a.button.secondary").Select(a => a.TextContent).ShouldBe(["Previous page", "Next page"]);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S11")]
    public void ContactRequests_Empty_IsAnEmptyBlock_AndRowsKeepTheirHooks()
    {
        var target = new ContactCardWire { Id = _listing, Title = "Found cat", Type = "Found", Species = "Cat", AreaText = "Vilnius", OccurredOn = new DateOnly(2026, 10, 14), Available = true };
        var item = new ContactRequestItemWire
        {
            Id = Guid.Parse("11111111-aaaa-4aaa-8aaa-111111111111"),
            Box = "received",
            Status = "Open",
            CreatedAt = new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero),
            ExpiresAt = new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
            Target = target,
            AttachedCount = 2,
        };
        _main.Setup(m => m.GetContactRequestsAsync("received", 1, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ContactRequestPageWire>.Success(
            new ContactRequestPageWire { Items = [item], Page = 1, PageSize = 20, Total = 1 }));
        _main.Setup(m => m.GetContactRequestsAsync("sent", 1, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ContactRequestPageWire>.Success(
            new ContactRequestPageWire { Items = [], Page = 1, PageSize = 20, Total = 0 }));

        Services.GetRequiredService<NavigationManager>().NavigateTo("/my/contact-requests");
        var rows = Render<ContactRequests>(p => p.AddCascadingValue(_http));
        var row = rows.Find("ul.cr-letters > li.cr-letter[data-request]");
        row.QuerySelector(".cr-stamp .no-photo")!.GetAttribute("aria-hidden").ShouldBe("true");
        row.QuerySelector("a.cr-title[data-open]")!.TextContent.ShouldBe("Found cat");
        row.QuerySelector("[data-status]")!.TextContent.ShouldBe("Waiting for your answer");
        row.QuerySelectorAll("p[data-row-actions] a.button-sm").Count.ShouldBe(2);

        Services.GetRequiredService<NavigationManager>().NavigateTo("/my/contact-requests?box=sent");
        var empty = Render<ContactRequests>(p => p.AddCascadingValue(_http));
        empty.Find("div.empty p.empty-title[data-empty]").TextContent.ShouldBe("No contact requests yet.");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S11")]
    public void ContactCard_Choice_HoldsTheBoxAtTheLeftAndALabelWithThumbTitleBadgesAndHint()
    {
        var card = new ContactCardWire { Id = _listing, Title = "My lost dog", Type = "Lost", Species = "Dog", AreaText = "Kaunas", OccurredOn = new DateOnly(2026, 10, 12), Available = true, ThumbnailPhotoId = _photo };

        var cut = Render<ContactCard>(p => p.Add(c => c.Card, card).Add(c => c.SelectName, "Input.Attached"));

        var row = cut.Find("li.contact-card-choice");
        row.FirstElementChild!.LocalName.ShouldBe("input");
        var label = row.QuerySelector("label")!;
        label.QuerySelector(".row-thumb img")!.GetAttribute("src").ShouldBe($"/listing-photos/{_listing:D}/{_photo:D}/thumb");
        label.QuerySelector(".contact-card-title")!.TextContent.ShouldBe("My lost dog");
        label.QuerySelector(".badge-type-lost")!.TextContent.ShouldBe("Lost");
        label.QuerySelector(".hint")!.TextContent.ShouldBe("Kaunas, 12 October 2026");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S11")]
    public void RequestPoster_TitleLinkIsTheCardTitle_AndAnUnavailableCardKeepsItsHook()
    {
        var cut = Render<RequestPoster>(p => p.Add(c => c.Card, new ContactCardWire { Id = _listing, Title = "A", Type = "Found", Available = true }));
        cut.Find("a.card-title").GetAttribute("href").ShouldBe($"/listings/{_listing:D}");

        var gone = Render<RequestPoster>(p => p.Add(c => c.Card, new ContactCardWire { Id = _listing, Available = false }));
        gone.Find("[data-unavailable]").TextContent.ShouldBe("No longer available");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S11")]
    public void Stylesheet_KeepsTheContactCancelLinkWithoutItsOldMargin_InsideTheActionRow()
    {
        var css = Css();

        css.ShouldContain(".contact-actions [data-cancel] {\n  margin-left: 0;");
        css.ShouldContain(".contact-card-choice label {");
        css.ShouldContain(".link-tiles {");
        css.ShouldContain(".danger-link {");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S11")]
    public void DestructiveButtons_AreInTheDangerColour_WithTheirWords()
    {
        var cut = Render<SubmitButton>(p => p.Add(b => b.Label, "Delete listing").Add(b => b.Danger, true));

        cut.Find("button").ClassList.ShouldBe(["button", "button-danger"]);
        cut.Find("button").TextContent.ShouldBe("Delete listing");
    }
}
