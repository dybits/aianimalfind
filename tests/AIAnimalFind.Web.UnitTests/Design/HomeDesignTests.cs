using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014 slice 6: Home without the recent listings.</summary>
public sealed class HomeDesignTests : WebTestContext
{
    private IRenderedComponent<Home> RenderHome(System.Security.Claims.ClaimsPrincipal principal, string uri = "/")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(uri);
        return Render<Home>(p => p.AddCascadingValue(State(principal)));
    }

    [Fact]
    [Trait("AC", "FEAT-014/S6")]
    public void Heading_TellsThePersonWhatToDo_InsteadOfTheProductName()
    {
        var cut = RenderHome(Anonymous());

        cut.FindAll("h1").Count.ShouldBe(1);
        cut.Find("h1").TextContent.ShouldBe("Lost a pet? Found one?Start here.");
        cut.Find("h1 br").ShouldNotBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-014/S6")]
    [InlineData("lost", "I lost a pet", "Post a photo and the area where you last saw them.", "/img/pet-dog.svg")]
    [InlineData("found", "I found a pet", "Tell the owner where the animal is now.", "/img/pet-cat.svg")]
    public void Tile_TheLinkHoldsOnlyTheTitle_TheSubLineAndStartAreBesideIt(string kind, string title, string sub, string picture)
    {
        var cut = RenderHome(Anonymous());

        var tile = cut.Find($"div.choice.choice-{kind}");
        var link = tile.QuerySelector($"a[href='/listings/new?type={kind}']")!;
        link.TextContent.ShouldBe(title);
        link.ClassList.ShouldContain("choice-link");
        link.QuerySelectorAll("*").Select(e => e.ClassList.Single()).ShouldBe(["choice-title"]);
        tile.QuerySelector("span.choice-sub")!.TextContent.ShouldBe(sub);
        tile.QuerySelector("span.choice-go")!.TextContent.ShouldBe("Start");
        link.ParentElement!.ClassList.ShouldContain("choice-text");
        var image = tile.QuerySelector("span.choice-art > img")!;
        image.GetAttribute("src").ShouldBe(picture);
        image.GetAttribute("alt").ShouldBe(string.Empty);
        tile.QuerySelectorAll("a").Length.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S6")]
    public void Note_SignedOut_SaysSignInFirstAndOffersBothLinks_AsNoNotice()
    {
        var cut = RenderHome(Anonymous());

        var note = cut.Find("p.hero-note");
        note.TextContent.ShouldBe("You will be asked to sign in first. Sign in or Create account");
        note.QuerySelector("a[href='/login']")!.TextContent.ShouldBe("Sign in");
        note.QuerySelector("a[href='/register']")!.TextContent.ShouldBe("Create account");
        cut.FindAll("p.notice").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S6")]
    public void Note_SignedIn_IsTheAccountLinkAlone()
    {
        var cut = RenderHome(User());

        cut.Find("p.hero-note").TextContent.ShouldBe("Go to your account");
        cut.Find("p.hero-note a").GetAttribute("href").ShouldBe("/account");
        cut.FindAll("a[href='/login'], a[href='/register']").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S6")]
    public void SignedOutNotice_SitsBetweenTheHeadingAndTheTiles()
    {
        var cut = RenderHome(Anonymous(), "/?signedOut=local");

        var notice = cut.Find("p.notice");
        notice.PreviousElementSibling!.LocalName.ShouldBe("h1");
        notice.NextElementSibling!.ClassList.ShouldContain("choices");
        notice.TextContent.ShouldBe("You were signed out on this device.");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S6")]
    public void BrowseListings_StaysAVisibleLink()
    {
        var cut = RenderHome(Anonymous());

        var browse = cut.Find("a.link-arrow[href='/listings']");
        browse.TextContent.ShouldBe("Browse listings");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S6")]
    public void Promises_AreTwoStatementsInTheMarigoldBand()
    {
        var cut = RenderHome(Anonymous());

        var band = cut.Find("section.promises[aria-label=Privacy]");
        band.QuerySelectorAll(".promise h2").Select(h => h.TextContent).ShouldBe(["Your exact location is not shown publicly.", "Your e-mail is not shown on listings."]);
        band.QuerySelectorAll(".promise p").Select(p => p.TextContent).ShouldBe(["The public page shows an approximate area.", "It is shared only if both people agree to a contact request."]);
        cut.Markup.ShouldNotContain("style=");
        cut.FindAll("script").ShouldBeEmpty();
    }
}
