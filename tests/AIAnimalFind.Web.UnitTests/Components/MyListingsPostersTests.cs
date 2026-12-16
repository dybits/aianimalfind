using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Account;
using AIAnimalFind.Web.Components.Layout;
using AIAnimalFind.Web.Components.Pages.My;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>FEAT-036: "My listings" as posters on the board, with the closed and removed ones on a sheet below.</summary>
public sealed class MyListingsPostersTests : WebTestContext
{
    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public MyListingsPostersTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
    }

    private static MyListingWire Item(string title, string status = "Active", int matches = 0, bool sighting = false) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        Type = "Lost",
        Species = "Dog",
        Status = status,
        AreaText = "Vilnius",
        OccurredOn = new DateOnly(2026, 12, 1),
        NewMatchCount = matches,
        SightingOnly = sighting,
    };

    private IRenderedComponent<MyListings> RenderMine(int total, int page, params MyListingWire[] items)
    {
        var list = new MyListingsWire { Items = [.. items], Page = page, PageSize = 20, Total = total };
        _main.Setup(m => m.GetMyListingsAsync(page, 20, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<MyListingsWire>.Success(list));
        Services.GetRequiredService<NavigationManager>().NavigateTo(page == 1 ? "/my/listings" : $"/my/listings?page={page}");
        return Render<MyListings>(p => p.AddCascadingValue(_http));
    }

    [Fact]
    [Trait("AC", "FEAT-036/US-1")]
    public void Page_UsesTheBleedLayout_AndTheHeadingIsTheFirstThingOnTheBoard()
    {
        typeof(MyListings).GetCustomAttribute<LayoutAttribute>()!.LayoutType.ShouldBe(typeof(BleedLayout));

        var cut = RenderMine(1, 1, Item("Lost dog - Vilnius"));

        cut.Find(".my-page.wrap-wide").FirstElementChild!.OuterHtml.ShouldContain("<h1 class=\"page-title\">My listings</h1>");
        cut.FindAll("h1").Count.ShouldBe(1);
        cut.FindAll(".night").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-036/US-1")]
    public void Page_ShowsNoCountLine()
    {
        var cut = RenderMine(7, 1, Item("A"), Item("B", "Closed"), Item("C", "Removed"));

        cut.Markup.ShouldNotContain("closed or removed");
        cut.Markup.ShouldNotContain("active,");
    }

    [Fact]
    [Trait("AC", "FEAT-036/US-1")]
    public void Grouping_MixedInput_ActivePostersFirst_EverythingElseOnTheSheet_OrderKept()
    {
        var cut = RenderMine(5, 1, Item("A1"), Item("C1", "Closed"), Item("A2"), Item("R1", "Removed"), Item("X1", "Matched"));

        cut.FindAll(".my-grid > li.my-card .card-title").Select(a => a.TextContent).ShouldBe(["A1", "A2"]);
        cut.Find("ul.my-grid").GetAttribute("aria-label").ShouldBe("Active listings");
        cut.Find("section.my-archive.tape h2").TextContent.ShouldBe("Closed and removed");
        cut.FindAll(".my-archive-list li a.row-title").Select(a => a.TextContent).ShouldBe(["C1", "R1", "X1"]);
    }

    [Fact]
    [Trait("AC", "FEAT-036/US-1")]
    public void Sheet_NotRenderedWithoutClosedOrRemovedItems()
    {
        var cut = RenderMine(1, 1, Item("A1"));

        cut.FindAll(".my-archive").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-036/US-1")]
    public void Tile_LastPage_FollowsTheLastActivePoster_Once()
    {
        var cut = RenderMine(21, 2, Item("A21"));

        cut.FindAll(".my-add").Count.ShouldBe(1);
        cut.Find(".my-grid").LastElementChild!.ClassList.ShouldContain("my-add");
        cut.Find(".my-add strong").TextContent.ShouldBe("Another animal?");
        cut.FindAll(".my-add a").Select(a => a.GetAttribute("href")).ShouldBe(["/listings/new?type=lost", "/listings/new?type=found"]);
    }

    [Fact]
    [Trait("AC", "FEAT-036/US-1")]
    public void Tile_MiddlePage_Absent()
    {
        var cut = RenderMine(61, 2, Item("A1"), Item("A2"));

        cut.FindAll(".my-add").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-036/US-1")]
    public void Tile_PageThatAlsoHoldsAClosedItem_FollowsTheActivePosters()
    {
        var cut = RenderMine(61, 2, Item("A1"), Item("C1", "Closed"));

        cut.FindAll(".my-add").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-036/US-1")]
    public void NoActivePoster_ShowsTheTwoLinksAsButtons_AndNoTile()
    {
        var cut = RenderMine(40, 2, Item("C1", "Closed"), Item("R1", "Removed"));

        cut.FindAll(".my-add").ShouldBeEmpty();
        cut.FindAll("ul.my-grid").ShouldBeEmpty();
        cut.FindAll(".my-another a").Select(a => a.GetAttribute("href")).ShouldBe(["/listings/new?type=lost", "/listings/new?type=found"]);
    }

    [Fact]
    [Trait("AC", "FEAT-036/US-1")]
    public void MatchesLine_LinksToTheMatchesSection_WithANameThatHasTheTitle_OnlyWhenThereAreMatches()
    {
        var withMatches = Item("Lost dog - Kaunas", matches: 2);
        var cut = RenderMine(2, 1, withMatches, Item("No matches"));

        var lines = cut.FindAll("a[data-new-matches]");
        lines.Count.ShouldBe(1);
        lines[0].GetAttribute("href").ShouldBe($"/listings/{withMatches.Id:D}#possible-matches");
        lines[0].GetAttribute("aria-label").ShouldBe("2 possible matches for Lost dog - Kaunas");
        lines[0].TextContent.ShouldBe("2 possible matches");
        lines[0].ClassList.ShouldContain("my-matches");
    }

    [Fact]
    [Trait("AC", "FEAT-036/US-1")]
    public void Buttons_HaveNamesWithTheTitle_AndTheVisibleWordFirst()
    {
        var item = Item("Lost dog - Kaunas");
        var closed = Item("Found cat - Klaipeda", "Closed");
        var cut = RenderMine(2, 1, item, closed);

        var actions = cut.FindAll(".my-actions a");
        actions.Select(a => a.TextContent).ShouldBe(["Edit", "Close"]);
        actions.Select(a => a.GetAttribute("aria-label")).ShouldBe(["Edit Lost dog - Kaunas", "Close Lost dog - Kaunas"]);
        actions[0].GetAttribute("href").ShouldBe($"/listings/{item.Id:D}/edit");
        actions[1].GetAttribute("href").ShouldBe($"/listings/{item.Id:D}/close");
        var open = cut.Find(".my-archive a.my-open");
        open.TextContent.ShouldBe("Open");
        open.GetAttribute("aria-label").ShouldBe("Open Found cat - Klaipeda");
        cut.FindAll(".my-archive a").Select(a => a.GetAttribute("href")).ShouldNotContain(href => href!.EndsWith("/edit") || href.EndsWith("/close"));
    }

    [Fact]
    [Trait("AC", "FEAT-036/US-1")]
    public void Poster_HasTheBandPhotoAreaDateAndSighting_InThatOrder()
    {
        var cut = RenderMine(1, 1, Item("Found dog", matches: 1, sighting: true));

        var card = cut.Find("li.my-card");
        card.Children.Select(e => e.ClassList[0]).ShouldBe(["badge-type", "card-photo", "my-matches", "card-body"]);
        card.QuerySelector(".card-body")!.Children.Select(e => e.ClassList.Length > 0 ? e.ClassList[0] : null).ShouldBe(["card-title", "meta", "meta", "card-badges", "my-actions"]);
        card.QuerySelector("[data-sighting-label]")!.TextContent.ShouldBe("Sighting - not in custody");
    }

    [Fact]
    [Trait("AC", "FEAT-036/US-1")]
    public void SiteCss_TheSheetAndTheEmptyPaper_AreTapedPaper_AndTheCardPhotoLooksUpward()
    {
        var css = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css")).Replace("\r\n", "\n", StringComparison.Ordinal);

        // .tape::before is absolute, so the paper must be its positioned parent and must not clip it.
        css.ShouldContain(".my-archive {\n  position: relative;");
        css.ShouldContain(".my-empty {\n  position: relative;");
        css.ShouldNotContain(".my-archive {\n  position: relative;\n  overflow");
        css.ShouldContain(".my-card .card-photo img {\n  object-position: 50% 22%;");
        css.ShouldContain(".my-matches,\n.my-actions {\n  position: relative;\n  z-index: 1;");
        css.ShouldNotContain(".badge-matches");
    }

    [Fact]
    [Trait("AC", "FEAT-036/US-1")]
    public void Empty_And_Unavailable_KeepTheirTexts()
    {
        var empty = RenderMine(0, 1);
        empty.Find(".empty.my-empty .empty-title").TextContent.ShouldBe("You have no listings yet");
        empty.FindAll(".my-grid").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-036/US-1")]
    public void Unavailable_ShowsTheNoticeUnderTheHeading_AndNothingElse()
    {
        _main.Setup(m => m.GetMyListingsAsync(It.IsAny<int>(), 20, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<MyListingsWire>.Failed(new MainFailure(503, null, MainFailure.NoFieldErrors, null, null, null)));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/my/listings");

        var cut = Render<MyListings>(p => p.AddCascadingValue(_http));

        cut.Find("h1").TextContent.ShouldBe("My listings");
        cut.Find(".notice-error").ShouldNotBeNull();
        cut.FindAll(".my-grid, .my-archive, .my-add, .pager").ShouldBeEmpty();
        _http.Response.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
    }
}
