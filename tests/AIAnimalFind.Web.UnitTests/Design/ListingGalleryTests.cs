using AIAnimalFind.Web.Components.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-035 slice 9: the enlarged photos - the markup the script needs, and what the script file may and must do.</summary>
public sealed class ListingGalleryTests : WebTestContext
{
    private static readonly Guid _listingId = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");

    private static List<PhotoWire> Photos(int count) => [.. Enumerable.Range(0, count).Select(i => new PhotoWire(Guid.Parse($"a0000000-0000-4000-8000-00000000000{i}"), i))];

    private IRenderedComponent<ListingPhotos> Render(int count, int current = 0) =>
        Render<ListingPhotos>(p => p.Add(c => c.ListingId, _listingId).Add(c => c.Photos, Photos(count)).Add(c => c.CurrentIndex, current).Add(c => c.Description, "a found cat"));

    private static string Script() => File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "js", "listing-gallery.js"));

    [Fact]
    [Trait("AC", "FEAT-035/US-1")]
    public void ManyPhotos_EveryLinkCarriesItsListingNumberAndBothFiles_TheLinksStayAsToday_AndTheDialogHasTheControls()
    {
        var cut = Render(4, current: 2);

        var links = cut.FindAll("a[data-gallery-n]");
        links.Select(a => a.GetAttribute("data-gallery-n")).Order().ShouldBe(["1", "2", "3", "4"]);
        links.ShouldAllBe(a => a.GetAttribute("data-gallery-full")!.EndsWith("/full", StringComparison.Ordinal) && a.GetAttribute("data-gallery-thumb")!.EndsWith("/thumb", StringComparison.Ordinal));
        cut.Find("a.print-big").GetAttribute("data-gallery-n").ShouldBe("3");
        cut.Find("a.print-big").GetAttribute("href").ShouldEndWith("/full");
        cut.FindAll("a.print-small").Select(a => a.GetAttribute("href")).ShouldBe([$"/listings/{_listingId:D}?photo=1", $"/listings/{_listingId:D}?photo=2", $"/listings/{_listingId:D}?photo=4"]);
        links.ShouldAllBe(a => a.GetAttribute("data-gallery-alt")!.StartsWith("Photo ", StringComparison.Ordinal) && a.GetAttribute("data-gallery-alt")!.EndsWith("of 4 of a found cat", StringComparison.Ordinal));

        var dialog = cut.Find("dialog[data-gallery-dialog]");
        dialog.GetAttribute("aria-label").ShouldBe("Photos");
        cut.Find("[data-gallery-close]").GetAttribute("aria-label").ShouldBe("Close the photos");
        cut.Find("[data-gallery-prev]").GetAttribute("aria-label").ShouldBe("Previous photo");
        cut.Find("[data-gallery-next]").GetAttribute("aria-label").ShouldBe("Next photo");
        cut.Find("[data-gallery-count]").GetAttribute("aria-live").ShouldBe("polite");
        cut.Find("[data-gallery-thumbs]").ShouldNotBeNull();
        cut.Find("[data-gallery-failed]").HasAttribute("hidden").ShouldBeTrue();
        dialog.GetAttribute("data-failed").ShouldBe("No photo");
        cut.Markup.ShouldNotContain("style=");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-1")]
    public void OnePhoto_HasNoPreviousNextCounterOrThumbnails_ButCanBeEnlargedAndClosed()
    {
        var cut = Render(1);

        cut.FindAll("a[data-gallery-n]").Count.ShouldBe(1);
        cut.FindAll("[data-gallery-prev], [data-gallery-next], [data-gallery-count], [data-gallery-thumbs]").ShouldBeEmpty();
        cut.Find("[data-gallery-close]").ShouldNotBeNull();
        cut.Find("[data-gallery-image]").GetAttribute("alt").ShouldBe(string.Empty);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-1")]
    public void NoPhoto_HasNoDialogAndNoGalleryLink()
    {
        var cut = Render(0);

        cut.FindAll("dialog, [data-gallery-n]").ShouldBeEmpty();
        cut.Find("p.no-photo").TextContent.ShouldBe("No photo");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-1")]
    public void Script_LeavesModifiedClicksAndMissingDialogsAlone_KeepsTheAddress_AndMakesNoRequestButImages()
    {
        var script = Script();

        script.ShouldContain("typeof dialog.showModal !== 'function'");
        script.ShouldContain("event.button !== 0");
        script.ShouldContain("event.ctrlKey");
        script.ShouldContain("event.shiftKey");
        script.ShouldContain("event.metaKey");
        script.ShouldContain("event.preventDefault();");
        foreach (var forbidden in new[] { "fetch(", "XMLHttpRequest", "sendBeacon", "WebSocket", "localStorage", "sessionStorage", "document.cookie", "innerHTML", "insertAdjacentHTML", "eval(", "history.", "location.", "createObjectURL" })
        {
            script.ShouldNotContain(forbidden);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-1")]
    public void Script_HasTheKeysWrapAroundSwipeFocusReturnScrollLockAndThePlaceholder()
    {
        var script = Script();

        foreach (var key in new[] { "ArrowRight", "ArrowLeft", "Home", "End" })
        {
            script.ShouldContain($"'{key}'");
        }

        script.ShouldContain("(index + items.length) % items.length");
        script.ShouldContain("touchstart");
        script.ShouldContain("touchend");
        script.ShouldContain("opener?.focus()");
        script.ShouldContain("[data-gallery-close]')?.focus()");
        script.ShouldContain("lightbox-open");
        script.ShouldContain("dialog.showModal()");
        script.ShouldContain("data-gallery-backdrop");
        script.ShouldContain("image.src = item.thumb;");
        script.ShouldContain("failed.hidden = false;");
        script.ShouldContain("aria-current");
        script.ShouldContain("sort((a, b) => a.number - b.number)");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-1")]
    public void Css_TheDialogIsOnTheTopLayer_HasNoTransitionName_AndTheFadeStopsForReducedMotion()
    {
        var css = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css")).Replace("\r\n", "\n", StringComparison.Ordinal);

        css.ShouldContain("html.lightbox-open {\n  overflow: hidden;");
        css.ShouldContain(".lightbox[open] {");
        css.ShouldContain("@media (prefers-reduced-motion: reduce) {\n  .lightbox[open] {\n    animation: none;");
        var rule = css[css.IndexOf("\n.lightbox {", StringComparison.Ordinal)..];
        rule[..rule.IndexOf('}', StringComparison.Ordinal)].ShouldNotContain("view-transition-name");
        css.ShouldNotContain("lightbox view-transition");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-1")]
    public void TheScript_IsLoadedOnTheDetailsPageOnly()
    {
        var app = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "App.razor"));

        app.ShouldContain("js/listing-gallery.js");
        app.ShouldContain("@if (IsDetailsPage)");
        app.ShouldContain("ListingPaths.IsDetails(HttpContext.Request.Path)");
        // The moderator page keeps its own gallery list and has no data-gallery section.
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Pages", "Admin", "Listings", "StaffListing.razor")).ShouldNotContain("data-gallery");
    }
}
