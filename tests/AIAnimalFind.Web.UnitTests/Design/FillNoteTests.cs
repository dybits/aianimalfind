using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Listings;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-039 T6: the note "what to fill in" as the server writes it: plain names, no state, lines by type and page. The states and the signals are the script's (a manual check).</summary>
public sealed class FillNoteTests : WebTestContext
{
    private readonly Mock<IMainApiClient> _main = new(MockBehavior.Strict);
    private readonly DefaultHttpContext _http = new() { User = VerifiedUser() };

    public FillNoteTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero));
        Services.AddSingleton(new ListingInputValidator(time));
        Services.AddSingleton<TimeProvider>(time);
    }

    private IRenderedComponent<FillNote> RenderNote(string? type, bool editing = false, ListingFormErrors? errors = null) =>
        Render<FillNote>(p => p.Add(n => n.Input, new ListingFormInput { Type = type }).Add(n => n.Editing, editing).Add(n => n.Errors, errors ?? ListingFormErrors.None));

    private static (string Key, bool Hidden)[] Lines(IRenderedComponent<FillNote> cut) =>
        [.. cut.FindAll("li[data-note-line]").Select(li => (li.GetAttribute("data-note-line")!, li.HasAttribute("hidden")))];

    [Theory]
    [Trait("AC", "FEAT-039/US-2")]
    [InlineData("Lost", false, "type:hidden photos species date description place area where:hidden")]
    [InlineData("Found", false, "type:hidden photos species date description place area where")]
    [InlineData(null, false, "type photos species date description place area where")]
    [InlineData("Lost", true, "photos date description place area where:hidden")]
    [InlineData("Found", true, "photos date description place area where")]
    public void Lines_FollowTheTypeAndThePage(string? type, bool editing, string expected)
    {
        var cut = RenderNote(type, editing);

        string.Join(' ', Lines(cut).Select(line => line.Hidden ? line.Key + ":hidden" : line.Key)).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-2")]
    public void TheServerMarkup_IsOneListOfPlainNames_WithoutAHrefAStateOrADrawnBox()
    {
        var cut = RenderNote("Found");

        cut.FindAll("ul").Count.ShouldBe(1);
        cut.Find("h2#note-heading").TextContent.ShouldBe("What to fill in");
        cut.Find("section").GetAttribute("aria-labelledby").ShouldBe("note-heading");
        cut.FindAll("a[href]").ShouldBeEmpty();
        cut.FindAll("[data-done], [data-note-ready]").ShouldBeEmpty();
        cut.FindAll("[data-note-word]").ShouldAllBe(word => word.TextContent == string.Empty);
        cut.FindAll(".lp-box").ShouldAllBe(box => box.GetAttribute("aria-hidden") == "true");
        cut.Markup.ShouldNotContain("style=");
        cut.Find("[data-note-status]").GetAttribute("role").ShouldBe("status");
        cut.Find("[data-note-status]").TextContent.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-2")]
    public void Texts_AreTheShortNames_AndOnlyTheDescriptionIsOptional()
    {
        var cut = RenderNote("Found");

        cut.FindAll("li[data-note-line] > a[data-note-link]").Select(link => link.TextContent.Trim()).ShouldBe(
            ["Lost or found", "Photo", "Species", "Date", "Description optional", "Place on the map", "Area name", "Where it is now"]);
        cut.FindAll(".lp-note-optional").Count.ShouldBe(1);
        cut.Find("li[data-note-line=description]").HasAttribute("data-optional").ShouldBeTrue();
        cut.FindAll("li[data-optional]").Count.ShouldBe(1);
    }

    [Theory]
    [Trait("AC", "FEAT-039/US-2")]
    [InlineData("Lost", "Photo helps most")]
    [InlineData("Found", "Photo")]
    [InlineData(null, "Photo")]
    public void ThePhotoLine_SaysItHelpsMostForALostPet_AndFollowsTheSwitch(string? type, string text)
    {
        var cut = RenderNote(type);

        var photo = cut.Find("li[data-note-line=photos] [data-kind-text]");
        photo.TextContent.ShouldBe(text);
        photo.GetAttribute("data-lost").ShouldBe("Photo helps most");
        photo.GetAttribute("data-found").ShouldBe("Photo");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-2")]
    public void OnTheEditPage_ThePhotoLineIsStaticText()
    {
        RenderNote("Lost", editing: true).FindAll("[data-kind-text]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-2")]
    public void Targets_AreTheIdsOfTheFieldsTheLinesGoTo()
    {
        var cut = RenderNote(null);

        cut.FindAll("li[data-note-line]").ToDictionary(li => li.GetAttribute("data-note-line")!, li => li.GetAttribute("data-target")).ShouldBe(new Dictionary<string, string?>
        {
            ["type"] = "type-lost",
            ["photos"] = "photos",
            ["species"] = "species-dog",
            ["date"] = "occurredOn",
            ["description"] = "description",
            ["place"] = "location-map",
            ["area"] = "areaText",
            ["where"] = "whereNow-withfinder",
        });
        cut.Find("li[data-note-line=place]").GetAttribute("data-target-fallback").ShouldBe("latitude");
        cut.Find("li[data-note-line=where]").GetAttribute("data-target-name").ShouldBe("whereNowName");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-2")]
    public void AServerError_IsWrittenSoTheScriptNeverSaysReady()
    {
        RenderNote("Lost").Find("section").HasAttribute("data-has-errors").ShouldBeFalse();
        var errors = new ListingFormErrors(new Dictionary<string, string[]> { ["species"] = ["Choose a species."] }, []);
        RenderNote("Lost", errors: errors).Find("section").HasAttribute("data-has-errors").ShouldBeTrue();
        RenderNote("Lost", errors: ListingFormErrors.OfSummary("Something went wrong.")).Find("section").HasAttribute("data-has-errors").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-2")]
    public void TheTextsForTheScript_AreWrittenByTheServer()
    {
        var section = RenderNote("Lost").Find("section");

        section.GetAttribute("data-text-progress").ShouldBe("{n} of {m} filled in");
        section.GetAttribute("data-text-ready").ShouldBe("Ready to hang");
        section.GetAttribute("data-word-done").ShouldBe("done");
        section.GetAttribute("data-word-missing").ShouldBe("missing");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-2")]
    public void New_TheNoteIsInTheFormBeforeTheButton_AndRenderingCallsNothingInMain()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/listings/new?type=found");
        var cut = Render<NewListing>(p => p.AddCascadingValue(_http));

        var all = cut.FindAll("form [data-fill-note], form button[data-wait-label]");
        all.Select(e => e.HasAttribute("data-fill-note")).ShouldBe([true, false]);
        cut.FindAll("[data-fill-note]").Count.ShouldBe(1);
        _main.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-2")]
    public void TheEditPage_HasTheNoteWithoutTypeAndSpecies()
    {
        var note = Render<FillNote>(p => p.Add(n => n.Input, new ListingFormInput { Type = "Found" }).Add(n => n.Editing, true));

        note.FindAll("li[data-note-line=type], li[data-note-line=species]").ShouldBeEmpty();
    }
}
