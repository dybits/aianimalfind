using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>FEAT-031 T6: the reason icons (one source) and the action wrapper of a match card.</summary>
public sealed class MatchCardTests : WebTestContext
{
    private static MatchCardWire Card(params string[] reasons) => new()
    {
        ListingId = Guid.Parse("c7a1e3f2-5b94-4d08-a6c1-9e2d4f8b0a37"),
        Kind = "Vector",
        Title = "Found cat - Antakalnis",
        Type = "Found",
        Species = "Cat",
        OccurredOn = new DateOnly(2026, 10, 15),
        AreaText = "Vilnius, Antakalnis",
        ScorePercent = 77,
        DistanceBand = "Under1Km",
        DaysApart = 1,
        Reasons = [.. reasons],
    };

    [Theory]
    [Trait("AC", "FEAT-031/US-3/S1")]
    [InlineData("SameMicrochip", "Same microchip")]
    [InlineData("SameSpecies", "Same species")]
    [InlineData("SimilarAppearance", "Similar appearance")]
    [InlineData("VerySimilarAppearance", "Very similar appearance")]
    [InlineData("Nearby", "Nearby")]
    [InlineData("CloseInTime", "Close in time")]
    [InlineData("DifferentColour", "Different colour")]
    [InlineData("DifferentSize", "Different size")]
    public void Reason_KnownCode_HasOneHiddenSvgAndItsTextOutsideTheSvg(string code, string text)
    {
        var cut = Render<MatchCard>(p => p.Add(c => c.Card, Card(code)));

        var item = cut.Find($"li[data-reason={code}]");
        var icons = item.QuerySelectorAll("svg[aria-hidden=true][focusable=false]");
        icons.Length.ShouldBe(1);
        icons[0].TextContent.Trim().ShouldBeEmpty();
        icons[0].QuerySelector("path")!.GetAttribute("d").ShouldNotBeNullOrWhiteSpace();
        icons[0].QuerySelector("path")!.GetAttribute("fill").ShouldBe("currentColor");
        item.QuerySelector("span")!.TextContent.ShouldBe(text);
        item.TextContent.Trim().ShouldBe(text);
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-3/S1")]
    public void Reason_EachKindOfReasonHasItsOwnDrawing_TheTwoAppearanceCodesShareOne()
    {
        string[] codes = ["SameMicrochip", "SameSpecies", "SimilarAppearance", "Nearby", "CloseInTime"];
        var paths = codes.Select(MatchReasonIcon.PathOf).ToList();

        paths.Distinct().Count().ShouldBe(5);
        MatchReasonIcon.PathOf("VerySimilarAppearance").ShouldBe(MatchReasonIcon.PathOf("SimilarAppearance"));
        MatchReasonIcon.PathOf("SomethingElse").ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S1")]
    public void Reason_TheTwoConflictCodes_ShareOneDrawingOfTheirOwn_AndTheTextCarriesTheMeaning()
    {
        string[] others = ["SameMicrochip", "SameSpecies", "SimilarAppearance", "Nearby", "CloseInTime"];

        MatchReasonIcon.PathOf("DifferentColour").ShouldBe(MatchReasonIcon.PathOf("DifferentSize"));
        others.Select(MatchReasonIcon.PathOf).ShouldNotContain(MatchReasonIcon.PathOf("DifferentColour"));
        UiText.MatchReasonText("DifferentColour").ShouldBe("Different colour");
        UiText.MatchReasonText("DifferentSize").ShouldBe("Different size");
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-3/S3")]
    public void Reason_UnknownCode_IsNotShownAtAll()
    {
        var cut = Render<MatchCard>(p => p.Add(c => c.Card, Card("SameSpecies", "FromTheFuture")));

        cut.FindAll("li[data-reason]").Count.ShouldBe(1);
        cut.FindAll("li[data-reason=FromTheFuture]").ShouldBeEmpty();
        cut.FindAll("svg").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-3/S1")]
    public void Reasons_List_IsTheMatchReasonsList_WithNoReasonTextInsideAnySvg()
    {
        var cut = Render<MatchCard>(p => p.Add(c => c.Card, Card("SameSpecies", "Nearby", "CloseInTime")));

        cut.Find("ul.reasons").ClassList.ShouldContain("match-reasons");
        cut.FindAll("li[data-reason]").Count.ShouldBe(3);
        cut.FindAll("svg").ShouldAllBe(svg => svg.TextContent.Trim().Length == 0);
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-3/S4")]
    public void Reason_MarkupIsTheSame_OnTheAuthorListAndTheStaffView()
    {
        // The staff view renders <MatchCard Card="card" /> with no Actions; the author list passes Actions. The reason markup must not differ.
        var staff = Render<MatchCard>(p => p.Add(c => c.Card, Card("Nearby")));
        var author = Render<MatchCard>(p => p.Add(c => c.Card, Card("Nearby")).Add(c => c.Actions, (RenderFragment)(b => b.AddContent(0, "x"))));

        author.Find("ul.reasons").OuterHtml.ShouldBe(staff.Find("ul.reasons").OuterHtml);
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-4/S1")]
    public void Actions_AreWrappedInOneMatchActionsBox_AndTheBoxIsAbsentWithoutActions()
    {
        var without = Render<MatchCard>(p => p.Add(c => c.Card, Card("Nearby")));
        var with = Render<MatchCard>(p => p.Add(c => c.Card, Card("Nearby")).Add(c => c.Actions, (RenderFragment)(b => b.AddMarkupContent(0, "<button>Go</button>"))));

        without.FindAll("[data-match-actions]").ShouldBeEmpty();
        with.Find("div.match-actions[data-match-actions] > button").TextContent.ShouldBe("Go");
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-3/S2")]
    public void ModerationQueueReasonsList_HasNoIcons()
    {
        // The queue lists report reasons as plain text in <ul class="reasons">; only the match card carries the icons.
        var markup = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Pages", "Admin", "Listings", "ModerationQueue.razor"));

        markup.ShouldNotContain("MatchReasonIcon");
        markup.ShouldNotContain("reason-icon");
    }
}
