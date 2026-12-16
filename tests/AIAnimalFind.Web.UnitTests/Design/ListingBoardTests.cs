using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Layout;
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

/// <summary>FEAT-035 slice 1: the pinned board of the listing page - the description note and its collapse, the details strip, the layout of every state.</summary>
public sealed class ListingBoardTests : WebTestContext
{
    private static readonly Guid _listingId = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _photoA = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");
    private static readonly Guid _photoB = Guid.Parse("b4e0f2d5-8c63-4a19-9f74-2d1e6b0c3f58");
    private static readonly Guid _photoC = Guid.Parse("c5f10306-9d74-4b2a-80a5-3e2f7c1d4a69");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public ListingBoardTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        MainClientDefaults.NoMatches(_main);
        _main.Setup(m => m.GetContactEligibilityAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ContactEligibilityWire>.Success(new ContactEligibilityWire { State = "Available" }));
    }

    private static ListingDetailsWire Listing(int photos = 3, string? description = "Friendly", bool details = true, bool author = false, bool oneFact = false) => new()
    {
        Id = _listingId,
        Title = "Found cat - Antakalnis",
        Type = "Found",
        Species = "Cat",
        Status = "Active",
        AreaText = "Vilnius, Antakalnis",
        ApproximateLocation = new ApproximateLocationWire(54.7233, 25.3327, 500),
        OccurredOn = new DateOnly(2026, 10, 14),
        Description = description,
        Breed = details ? "Mixed" : null,
        Colour = details && !oneFact ? "Grey" : null,
        Size = details && !oneFact ? "Small" : null,
        Photos = [.. new[] { new PhotoWire(_photoA, 0), new PhotoWire(_photoB, 1), new PhotoWire(_photoC, 2) }.Take(photos)],
        Viewer = new ViewerWire(author, false),
        ExactLocation = author ? new ExactLocationWire(54.723412, 25.332198) : null,
    };

    private IRenderedComponent<ListingDetails> Render(ListingDetailsWire listing, bool signedIn = false)
    {
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(listing));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}");
        return Render<ListingDetails>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http).AddCascadingValue(State(signedIn ? User() : Anonymous())));
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-2")]
    [InlineData(0, false)]
    [InlineData(300, false)]
    [InlineData(368, false)]
    [InlineData(369, true)]
    [InlineData(2000, true)]
    public void Collapse_OnTheEstimatedLines_OfOneLongParagraph(int length, bool expected) =>
        DescriptionCollapse.NeedsCollapse(new string('x', length)).ShouldBe(expected);

    [Fact]
    [Trait("AC", "FEAT-035/US-2")]
    public void Collapse_CountsEveryLineAtLeastOnce_NineShortLinesCollapse_EightDoNot()
    {
        DescriptionCollapse.NeedsCollapse(string.Join('\n', Enumerable.Repeat("a", 9))).ShouldBeTrue();
        DescriptionCollapse.NeedsCollapse(string.Join('\n', Enumerable.Repeat("a", 8))).ShouldBeFalse();
        DescriptionCollapse.NeedsCollapse(null).ShouldBeFalse();
        DescriptionCollapse.NeedsCollapse(string.Empty).ShouldBeFalse();
        DescriptionCollapse.NeedsCollapse("x\n\n\n\n\n\n\n\n").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-2")]
    public void Description_ShortText_HasNoDetailsControl_AndLongTextHasTheDetailsBeforeTheParagraph()
    {
        Render(Listing(description: new string('x', 300))).FindAll("details.note-more").ShouldBeEmpty();

        var cut = Render(Listing(description: new string('y', 2000)));
        var more = cut.Find("details.note-more");
        more.NextElementSibling!.ClassList.ShouldContain("description");
        more.QuerySelector(".more")!.TextContent.ShouldBe("Show full description");
        more.QuerySelector(".less")!.TextContent.ShouldBe("Show less");
        more.HasAttribute("open").ShouldBeFalse();
        cut.Find("p.description").TextContent.ShouldBe(new string('y', 2000));
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-2")]
    public void NoDescription_OwnerGetsTheHint_VisitorGetsNoNote()
    {
        var owner = Render(Listing(description: null, author: true), signedIn: true);
        owner.Find("section[aria-label=Description] p.description").TextContent.ShouldBe(UiText.OwnerNoDescriptionHint);
        owner.FindAll("a.button, button").Any(b => b.TextContent.Contains("description", StringComparison.OrdinalIgnoreCase)).ShouldBeFalse();

        var visitor = Render(Listing(description: "   "));
        visitor.FindAll("section[aria-label=Description]").ShouldBeEmpty();
        visitor.Markup.ShouldNotContain(UiText.OwnerNoDescriptionHint);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-2")]
    public void Description_IsEncoded_NeverHtml()
    {
        var cut = Render(Listing(description: "<img src=x onerror=alert(1)>"));

        cut.FindAll(".description img").ShouldBeEmpty();
        cut.Find(".description").TextContent.ShouldBe("<img src=x onerror=alert(1)>");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-1")]
    public void DetailsNote_WithOneFact_StaysInTheColumn_BecauseAStripWouldLookEmpty()
    {
        var cut = Render(Listing(1, oneFact: true));

        cut.FindAll(".board-strip").ShouldBeEmpty();
        cut.FindAll(".board-notes section[aria-label=Details] dt").Count.ShouldBe(1);
        cut.Find(".board-grid").ClassList.ShouldContain("board-grid-nostrip");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-1")]
    public void LargePhoto_IsShownWhole_AndItsBlurredFillIsDecoration()
    {
        var cut = Render(Listing(1));

        var images = cut.FindAll("a.print-big img");
        images.Count.ShouldBe(2);
        images[0].ClassList.ShouldContain("photo");
        images[1].ClassList.ShouldContain("print-fill");
        images[1].GetAttribute("alt").ShouldBeEmpty();
        images[1].GetAttribute("aria-hidden").ShouldBe("true");
        var css = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = css.IndexOf(".print-photo .photo {\n", StringComparison.Ordinal);
        css[start..css.IndexOf('}', start)].ShouldContain("object-fit: contain;");
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-1")]
    [InlineData(1, true, true)]
    [InlineData(2, true, true)]
    [InlineData(3, true, false)]
    [InlineData(5, true, false)]
    [InlineData(1, false, false)]
    public void DetailsNote_StandsInTheStripBelowForFewerThanThreePhotos_AndInTheColumnOtherwise(int photos, bool details, bool inStrip)
    {
        var cut = Render(Listing(photos, details: details));

        cut.FindAll(".board-strip section[aria-label=Details]").Count.ShouldBe(inStrip ? 1 : 0);
        cut.FindAll(".board-notes section[aria-label=Details]").Count.ShouldBe(!inStrip && details ? 1 : 0);
        cut.Find(".board-grid").ClassList.Contains("board-grid-nostrip").ShouldBe(!inStrip);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-1")]
    public void DomOrder_IsThePhoneOrder_PhotosPanelNotesStripWide()
    {
        var cut = Render(Listing(2));

        var children = cut.Find(".board-grid").Children.Select(c => c.ClassList.First(n => n is "board-photos" or "details-panel" or "board-notes" or "board-strip" or "board-wide")).ToArray();
        children.ShouldBe(["board-photos", "details-panel", "board-notes", "board-strip", "board-wide"]);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void ThePage_UsesTheNightLayout_ForEveryState()
    {
        typeof(ListingDetails).GetCustomAttribute<LayoutAttribute>()!.LayoutType.ShouldBe(typeof(ListingLayout));
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-1")]
    public void Panel_HasTheTapeClass_AndTheActionsKeepTheirOrder()
    {
        var cut = Render(Listing(author: true), signedIn: true);

        cut.Find("aside.details-panel").ClassList.ShouldContain("tape");
        cut.FindAll("[data-author-actions] > a").Select(a => a.TextContent).ShouldBe(["Edit", "Close", "Delete"]);
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-6")]
    [InlineData(404)]
    [InlineData(410)]
    [InlineData(429)]
    [InlineData(503)]
    public void ErrorStates_KeepTheirStatus_AndLeaveTheStatusCodePagesOn(int status)
    {
        // A 404 set by a page has no body from the Blazor endpoint: the status code pages must stay on so that /not-found is re-executed (NotFoundLayout draws it in the night layout).
        // Verified once with a real in-memory request in a scratch host: 404 + pages on = generic page, 404 + pages off = empty body, 410/429/503 = the page's own body either way.
        // A test of the full pipeline would need a test-host package that the project does not use; the framework behaviour itself stays a manual check.
        var feature = new Microsoft.AspNetCore.Diagnostics.StatusCodePagesFeature { Enabled = true };
        _http.Features.Set<Microsoft.AspNetCore.Diagnostics.IStatusCodePagesFeature>(feature);
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Failed(status == 503 ? MainFailure.Unavailable(MainUnavailableReason.Timeout) : new MainFailure(status, null, MainFailure.NoFieldErrors, null, null, null)));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}");

        Render<ListingDetails>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http).AddCascadingValue(State(Anonymous())));

        _http.Response.StatusCode.ShouldBe(status);
        feature.Enabled.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void WakingState_KeepsItsStatus_AndLeavesTheStatusCodePagesOn()
    {
        var feature = new Microsoft.AspNetCore.Diagnostics.StatusCodePagesFeature { Enabled = true };
        _http.Features.Set<Microsoft.AspNetCore.Diagnostics.IStatusCodePagesFeature>(feature);
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Waking)));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}");

        Render<ListingDetails>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http).AddCascadingValue(State(Anonymous())));

        _http.Response.StatusCode.ShouldBe(503);
        feature.Enabled.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void ASuccessfulListing_LeavesTheStatusCodePagesAlone()
    {
        var feature = new Microsoft.AspNetCore.Diagnostics.StatusCodePagesFeature { Enabled = true };
        _http.Features.Set<Microsoft.AspNetCore.Diagnostics.IStatusCodePagesFeature>(feature);

        Render(Listing());

        feature.Enabled.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-6")]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10", true)]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/close", false)]
    [InlineData("/nothing-here", false)]
    [InlineData("/listings", false)]
    public void TheNotFoundPage_ReExecutedForAListing_GetsTheListingLayout_AndOtherAddressesTheSheetLayout_BothWithTheNightHeader(string original, bool night)
    {
        _http.Features.Set<Microsoft.AspNetCore.Diagnostics.IStatusCodeReExecuteFeature>(new Microsoft.AspNetCore.Diagnostics.StatusCodeReExecuteFeature { OriginalPath = original });

        var cut = Render<NotFoundLayout>(p => p.AddCascadingValue(_http).AddCascadingValue(State(Anonymous())).Add(l => l.Body, "<p id=\"body\">x</p>"));

        // Since slice 6 every layout has the night header; the listing address keeps the listing layout (back strip, 92 rem).
        cut.FindAll(".night").Count.ShouldBe(1);
        cut.FindAll(".night-sky").Count.ShouldBe(1);
        cut.FindAll(".listing-shell").Count.ShouldBe(night ? 1 : 0);
        cut.FindAll(".night.night-wide").Count.ShouldBe(night ? 1 : 0);
        cut.FindAll("main.page-bleed").Count.ShouldBe(1);
        cut.FindAll("header.site-header").Count.ShouldBe(1);
        cut.FindAll("main").Count.ShouldBe(1);
        cut.FindAll("#body").Count.ShouldBe(1);
        if (night)
        {
            // The listing address shows the same night header and the Back button.
            cut.Find("a.link-back").TextContent.ShouldBe("Back to listings");
            cut.Find("main #body").ShouldNotBeNull();
        }
        (typeof(AIAnimalFind.Web.Components.Pages.NotFound).GetCustomAttribute<LayoutAttribute>()!.LayoutType).ShouldBe(typeof(NotFoundLayout));
    }
}
