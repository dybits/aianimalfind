using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Listings;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Components.Pages.My;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>FEAT-017 T20: the "Possible matches" section of the author's listing page, the dismissal and the badge of "My listings".</summary>
public sealed class PossibleMatchesSectionTests : WebTestContext
{
    private const string Chip = "985112345678901";

    private static readonly Guid _id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _counterpart = Guid.Parse("c7a1e3f2-5b94-4d08-a6c1-9e2d4f8b0a37");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public PossibleMatchesSectionTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        Services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero)));
        _http.RequestServices = new ServiceCollection().BuildServiceProvider();
    }

    private static ListingDetailsWire Listing(bool author, string status = "Active") => new()
    {
        Id = _id,
        Title = "Lost cat - Antakalnis",
        Type = "Lost",
        Species = "Cat",
        Status = status,
        AreaText = "Vilnius, Antakalnis",
        ApproximateLocation = new ApproximateLocationWire(54.7233, 25.3327, 500),
        OccurredOn = new DateOnly(2026, 10, 14),
        HasChip = true,
        Photos = [],
        Viewer = new ViewerWire(author, false),
        ChipNumber = author ? Chip : null,
        ExactLocation = author ? new ExactLocationWire(54.723412, 25.332198) : null,
    };

    private static MatchCardWire Card(string kind = "Chip", string[]? reasons = null, int score = 100) => new()
    {
        ListingId = _counterpart,
        Kind = kind,
        Title = "Found cat - Antakalnis",
        Type = "Found",
        Species = "Cat",
        OccurredOn = new DateOnly(2026, 10, 15),
        AreaText = "Vilnius, Antakalnis",
        ScorePercent = score,
        DistanceBand = "From1To5Km",
        DaysApart = 1,
        Reasons = [.. reasons ?? ["SameMicrochip"]],
    };

    private void ListingReturns(ListingDetailsWire listing) =>
        _main.Setup(m => m.GetListingAsync(_id, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(listing));

    private void MatchesReturn(ListingMatchesWire wire) =>
        _main.Setup(m => m.GetMatchesAsync(_id, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingMatchesWire>.Success(wire));

    private static ListingMatchesWire Matches(string state, params MatchCardWire[] chip) =>
        new() { AnalysisState = state, ChipItems = [.. chip], MoreChipMatches = 0, Items = [] };

    private IRenderedComponent<ListingDetails> RenderDetails(string? dismissed = null, string? tier = null)
    {
        var query = string.Join("&", new[] { dismissed is null ? null : $"dismissed={dismissed}", tier is null ? null : $"tier={tier}" }.Where(part => part is not null));
        Services.GetRequiredService<NavigationManager>().NavigateTo(query.Length == 0 ? $"/listings/{_id:D}" : $"/listings/{_id:D}?{query}");
        return Render<ListingDetails>(p => p.Add(c => c.Id, _id).AddCascadingValue(_http));
    }

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    [Fact]
    [Trait("AC", "FEAT-017/US-4/S1")]
    public void Section_Author_FetchesAndRendersChipCardsFirst()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(Matches("NotStartedChipMatch", Card()));

        var cut = RenderDetails();

        var section = cut.Find("[data-possible-matches]");
        section.Id.ShouldBe("possible-matches");
        section.QuerySelector("h2")!.TextContent.ShouldBe(UiText.PossibleMatchesHeading);
        section.QuerySelectorAll("[data-match-card]").Length.ShouldBe(1);
        section.QuerySelector("[data-match-card]")!.TextContent.ShouldContain("Same microchip");
        section.QuerySelector("[data-match-card]")!.TextContent.ShouldContain("100%");
        _main.Verify(m => m.GetMatchesAsync(_id, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-10/S4")]
    public void Section_Visitor_NotRenderedAndNotFetched()
    {
        ListingReturns(Listing(author: false));

        var cut = RenderDetails();

        cut.FindAll("[data-possible-matches]").ShouldBeEmpty();
        _main.Verify(m => m.GetMatchesAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-4/S7")]
    public void Section_OtherUser_NotFetched()
    {
        // Another signed-in user gets the public shape of the listing (viewer.isAuthor false): no section and no call.
        ListingReturns(Listing(author: false));
        MatchesReturn(Matches("Analysed", Card()));

        var cut = RenderDetails();

        cut.Markup.ShouldNotContain("possible-matches");
        _main.Verify(m => m.GetMatchesAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-4/S5")]
    [InlineData("Closed")]
    [InlineData("Removed")]
    public void Section_AuthorNotActive_NotRenderedAndNotFetched(string status)
    {
        ListingReturns(Listing(author: true, status));

        RenderDetails().FindAll("[data-possible-matches]").ShouldBeEmpty();
        _main.Verify(m => m.GetMatchesAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public void Section_State_NotStartedChipMatch_ShowsNotice()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(Matches("NotStartedChipMatch", Card()));

        RenderDetails().Find("[data-analysis-state]").TextContent.ShouldBe(UiText.AnalysisNotStartedChipMatch);
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-10/S3")]
    [Trait("AC", "FEAT-017/US-9/S5")]
    [InlineData("Pending", "We are still analysing your photo")]
    [InlineData("Analysing", "We are still analysing your photo")]
    [InlineData("Held", "We are still analysing your photo")]
    [InlineData("SomeFutureState", "AI suggestions are not available right now")]
    [InlineData("NoPhoto", "Add a photo so we can look for matches.")]
    [InlineData("Unusable", "We could not use this photo; add a clearer photo")]
    [InlineData("Unavailable", "AI suggestions are not available right now")]
    public void Section_State_Texts_AndChipCardsStillShown(string state, string text)
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(Matches(state, Card()));

        var cut = RenderDetails();

        cut.Find("[data-analysis-state]").TextContent.ShouldContain(text);
        cut.FindAll("[data-chip-matches] [data-match-card]").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-1/S1")]
    public void Section_NoPhoto_ShowsTheTextAndTheLinkToTheEditPhotos_NotTheAnalysingText()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(Matches("NoPhoto"));

        var cut = RenderDetails();

        var notice = cut.Find("[data-analysis-state=NoPhoto]");
        notice.GetAttribute("role").ShouldBe("status");
        notice.TextContent.ShouldContain("Add a photo so we can look for matches.");
        notice.TextContent.ShouldNotContain("still analysing");
        var link = notice.QuerySelector("a[data-add-photo]")!;
        link.GetAttribute("href").ShouldBe($"/listings/{_id:D}/edit#photos");
        link.TextContent.Trim().ShouldBe("Add a photo");
        // The sentence and the link are separated by a space ("matches.Add a photo" was found in the local manual check).
        notice.TextContent.ShouldContain("matches. Add a photo");
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-1/S2")]
    public void Section_NoPhoto_WithAChipMatch_ShowsTheChipCardBeforeTheText()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(Matches("NoPhoto", Card()));

        var cut = RenderDetails();

        var section = cut.Find("[data-possible-matches]").InnerHtml;
        section.IndexOf("data-chip-matches", StringComparison.Ordinal).ShouldBeLessThan(section.IndexOf("data-analysis-state=\"NoPhoto\"", StringComparison.Ordinal));
        cut.FindAll("[data-chip-matches] [data-match-card]").Count.ShouldBe(1);
    }

    [Theory]
    [Trait("AC", "FEAT-031/US-1/S3")]
    [InlineData("Pending")]
    [InlineData("Analysing")]
    [InlineData("Unusable")]
    [InlineData("Unavailable")]
    public void Section_OtherStates_HaveNoAddPhotoLink(string state)
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(Matches(state));

        RenderDetails().FindAll("a[data-add-photo]").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-031/US-1/S1")]
    [InlineData("NoPhoto", "Add a photo so we can look for matches.")]
    [InlineData("Pending", "We are still analysing your photo.")]
    [InlineData("Analysing", "We are still analysing your photo.")]
    [InlineData("Held", "We are still analysing your photo.")]
    [InlineData("Disabled", "AI suggestions are switched off for now.")]
    [InlineData("Bogus", "AI suggestions are not available right now.")]
    [InlineData(null, "AI suggestions are not available right now.")]
    public void AnalysisStateText_MapsStates_UnknownIsUnavailable(string? state, string expected)
    {
        UiText.AnalysisStateText(state).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-1/S3")]
    public void AnalysisStateText_Analysed_HasNothingToSay()
    {
        UiText.AnalysisStateText("Analysed").ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S5")]
    public void Section_Unavailable_WhenMainFails_SaysSoAndKeepsThePage()
    {
        ListingReturns(Listing(author: true));
        _main.Setup(m => m.GetMatchesAsync(_id, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingMatchesWire>.Failed(new MainFailure(503, null, MainFailure.NoFieldErrors, null, null, MainUnavailableReason.ServerError)));

        var cut = RenderDetails();

        cut.Find("[data-unavailable]").TextContent.ShouldBe(UiText.AnalysisUnavailable);
        cut.Find("h1").TextContent.ShouldBe("Lost cat - Antakalnis");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-10/S2")]
    public void Section_EmptyAnalysed_ShowsNoLikelyMatchesText()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(Matches("Analysed"));

        var cut = RenderDetails();

        cut.Find("[data-no-matches]").TextContent.ShouldBe(UiText.NoLikelyMatches);
        cut.FindAll("[data-analysis-state]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S1")]
    public void Section_UnknownReasonCode_Ignored()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(Matches("Analysed", Card(reasons: ["SameMicrochip", "NewCodeFromTheFuture"])));

        var cut = RenderDetails();

        cut.FindAll("[data-reason]").Select(r => r.GetAttribute("data-reason")).ShouldBe(["SameMicrochip"]);
        cut.Markup.ShouldNotContain("NewCodeFromTheFuture");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-5/S1")]
    public void Section_MoreChipMatches_ShowsTheCountAsText()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(new ListingMatchesWire { AnalysisState = "Analysed", ChipItems = [Card()], MoreChipMatches = 4, Items = [] });

        RenderDetails().Find("[data-more]").TextContent.ShouldBe("and 4 more");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public async Task Section_Dismiss_PostsAndRedirectsWithTheDismissedMarker()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(Matches("Analysed", Card()));
        _main.Setup(m => m.DismissMatchAsync(_id, _counterpart, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<bool>.Success(true));
        var cut = RenderDetails();

        await cut.Find("[data-chip-matches] form").SubmitAsync();

        _main.Verify(m => m.DismissMatchAsync(_id, _counterpart, It.IsAny<CancellationToken>()), Times.Once);
        Uri.ShouldContain($"/listings/{_id:D}?dismissed={_counterpart:D}");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public async Task Section_DismissedMarker_ShowsRemovedWithAnUndoFormThatPosts()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(Matches("Analysed"));
        _main.Setup(m => m.UndoDismissalAsync(_id, _counterpart, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<bool>.Success(true));
        var cut = RenderDetails(_counterpart.ToString("D"));

        cut.Find("[data-dismissed]").TextContent.ShouldBe(UiText.RemovedFromList);
        cut.Find("[data-match-messages]").GetAttribute("aria-live").ShouldBe("polite");
        await cut.Find("[data-match-messages] form").SubmitAsync();

        _main.Verify(m => m.UndoDismissalAsync(_id, _counterpart, It.IsAny<CancellationToken>()), Times.Once);
        Uri.ShouldEndWith($"/listings/{_id:D}#possible-matches");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public void Section_DismissedMarkerThatIsNotAGuid_IsIgnored()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(Matches("Analysed"));

        RenderDetails("<script>").FindAll("[data-dismissed]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-10/S5")]
    public void Section_A11y_LiveRegionAndTextScore()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(Matches("Analysed", Card("Vector", ["SameSpecies", "SimilarAppearance"], 82)));

        var cut = RenderDetails();

        cut.Find("[data-possible-matches]").GetAttribute("aria-labelledby").ShouldBe("possible-matches-heading");
        cut.Find("[data-score]").TextContent.ShouldBe("82%");
        cut.Find("[data-match-card] img, [data-match-card] .no-photo").ShouldNotBeNull();
        cut.FindAll("[data-reason]").Select(r => r.TextContent).ShouldBe(["Same species", "Similar appearance"]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-4/S3")]
    public void Markup_NeverContainsChipOfAnyoneElse()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(Matches("NotStartedChipMatch", Card()));

        var section = RenderDetails().Find("[data-possible-matches]").OuterHtml;

        section.ShouldNotContain(Chip);
        section.ShouldNotContain("mailto:", Case.Insensitive);
        section.ShouldNotContain("tel:", Case.Insensitive);
    }

    // ---- AI suggestions (FEAT-017 T28) ----

    private static ListingMatchesWire WithSuggestions(params MatchCardWire[] items) =>
        new() { AnalysisState = "Analysed", ChipItems = [], MoreChipMatches = 0, Items = [.. items] };

    [Fact]
    [Trait("AC", "FEAT-017/US-10/S1")]
    public void Vector_Cards_ShowReasonsPercentBandDays()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(WithSuggestions(Card("Vector", ["SameSpecies", "VerySimilarAppearance", "Nearby", "CloseInTime"], 91)));

        var card = RenderDetails().Find("[data-ai-matches] [data-match-card]");

        card.QuerySelector("[data-score]")!.TextContent.ShouldBe("91%");
        card.QuerySelectorAll("[data-reason]").Select(r => r.TextContent).ShouldBe(["Same species", "Very similar appearance", "Nearby", "Close in time"]);
        card.QuerySelector("[data-distance-days]")!.TextContent.ShouldContain("1 to 5 km away");
        card.QuerySelector("[data-distance-days]")!.TextContent.ShouldContain("1 day apart");
        card.QuerySelector("[data-why]")!.TextContent.ShouldBe(UiText.WhyThisMatch);
        card.GetAttribute("data-kind").ShouldBe("vector");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-10/S2")]
    public void Vector_Empty_ShowsNoLikelyMatchesText()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(WithSuggestions());

        var cut = RenderDetails();

        cut.Find("[data-no-matches]").TextContent.ShouldBe("No likely matches yet. We will keep looking as new listings arrive.");
        cut.FindAll("[data-ai-heading]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-10/S1")]
    public void Vector_Label_IsAiSuggestionsMayBeWrong()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(WithSuggestions(Card("Vector", ["SameSpecies"], 70)));

        RenderDetails().Find("[data-ai-heading]").TextContent.ShouldBe("AI suggestions - may be wrong");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-10/S5")]
    public async Task Vector_A11y_KeyboardFormsAndTextScore_DismissPosts()
    {
        ListingReturns(Listing(author: true));
        MatchesReturn(WithSuggestions(Card("Vector", ["SameSpecies"], 70)));
        _main.Setup(m => m.DismissMatchAsync(_id, _counterpart, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<bool>.Success(true));
        var cut = RenderDetails();

        cut.Find("[data-ai-matches] [data-score]").TextContent.ShouldBe("70%");
        cut.Find("[data-ai-matches] button[type=submit]").TextContent.ShouldBe(UiText.NotTheSameAnimal);
        await cut.Find("[data-ai-matches] form").SubmitAsync();

        _main.Verify(m => m.DismissMatchAsync(_id, _counterpart, It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---- FEAT-022: tiers ----

    private void TierReturns(int tier, ListingMatchesWire wire) =>
        _main.Setup(m => m.GetMatchesAsync(_id, tier, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingMatchesWire>.Success(wire));

    private static ListingMatchesWire Tiered(int shown, int hidden, int? next, params int[] scores) =>
        new() { AnalysisState = "Analysed", ChipItems = [], MoreChipMatches = 0, Items = [.. scores.Select(score => Card("Vector", ["SameSpecies"], score))], ShownTier = shown, HiddenCount = hidden, NextTier = next };

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S1")]
    public void Tiers_Default_ShowsTheHiddenCount_AndALinkToTheNextTier()
    {
        ListingReturns(Listing(author: true));
        TierReturns(0, Tiered(0, 3, 1, 85, 40));

        var cut = RenderDetails();

        cut.Find("[data-match-counts]").TextContent.ShouldBe("Showing 2 matches · 3 less likely hidden");
        var link = cut.Find("[data-show-less-likely]");
        link.TagName.ShouldBe("A");
        link.GetAttribute("href").ShouldBe($"/listings/{_id:D}?tier=1#possible-matches");
        link.TextContent.ShouldBe("Show less likely matches (3 more)");
        _main.Verify(m => m.GetMatchesAsync(_id, 0, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S2")]
    public void Tiers_AfterAReveal_TheLinkPointsToTheNextTier_AndGoesWhenNothingIsHidden()
    {
        ListingReturns(Listing(author: true));
        TierReturns(1, Tiered(1, 2, 2, 85, 40, 25));
        TierReturns(3, Tiered(3, 0, null, 85, 40, 25, 15, 7));

        RenderDetails(tier: "1").Find("[data-show-less-likely]").GetAttribute("href").ShouldBe($"/listings/{_id:D}?tier=2#possible-matches");

        var last = RenderDetails(tier: "3");
        last.FindAll("[data-show-less-likely]").ShouldBeEmpty();
        last.Find("[data-match-counts]").TextContent.ShouldBe("Showing 5 matches");
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S4")]
    public void Tiers_TheControl_IsAPlainLinkThatWorksWithoutScript_AndIsPartOfALiveStatusRegion()
    {
        ListingReturns(Listing(author: true));
        TierReturns(0, Tiered(0, 3, 1, 85));

        var cut = RenderDetails();

        var link = cut.Find("[data-show-less-likely]");
        link.Attributes.Select(attribute => attribute.Name).ShouldNotContain(name => name.StartsWith("on", StringComparison.OrdinalIgnoreCase));
        link.ClassList.ShouldContain("button");
        link.TextContent.ShouldContain("3");
        cut.Find("[data-match-status]").GetAttribute("role").ShouldBe("status");
        cut.Find("[data-match-status] [data-match-counts]").TextContent.ShouldContain("3 less likely hidden");
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S5")]
    public void Tiers_OneMatchIsSingular()
    {
        ListingReturns(Listing(author: true));
        TierReturns(0, Tiered(0, 0, null, 85));

        RenderDetails().Find("[data-match-counts]").TextContent.ShouldBe("Showing 1 match");
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S9")]
    public void Tiers_OnlyWeakPairs_SayNoStrongMatches_AndKeepTheControl()
    {
        ListingReturns(Listing(author: true));
        TierReturns(0, Tiered(0, 2, 1));

        var cut = RenderDetails();

        cut.Find("[data-no-strong-matches]").TextContent.ShouldBe(UiText.NoStrongMatches);
        cut.FindAll("[data-no-matches]").ShouldBeEmpty();
        cut.Find("[data-show-less-likely]").TextContent.ShouldBe("Show less likely matches (2 more)");
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S8")]
    public void Tiers_NothingAtAll_SaysNoLikelyMatches_AndHasNoControl()
    {
        ListingReturns(Listing(author: true));
        TierReturns(0, Tiered(0, 0, null));

        var cut = RenderDetails();

        cut.Find("[data-no-matches]").TextContent.ShouldBe(UiText.NoLikelyMatches);
        cut.FindAll("[data-show-less-likely], [data-no-strong-matches], [data-match-counts]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S11")]
    public void Tiers_ChipItems_AreShownWhateverTheTier()
    {
        ListingReturns(Listing(author: true));
        TierReturns(0, new ListingMatchesWire { AnalysisState = "NotStartedChipMatch", ChipItems = [Card()], Items = [], ShownTier = 0, HiddenCount = 1, NextTier = 3 });

        var cut = RenderDetails();

        cut.FindAll("[data-chip-matches] [data-match-card]").Count.ShouldBe(1);
        cut.Find("[data-no-strong-matches]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S5")]
    public void Tiers_ChipOnlyWithHiddenSuggestions_CountsTheChipMatch()
    {
        ListingReturns(Listing(author: true));
        TierReturns(0, new ListingMatchesWire { AnalysisState = "NotStartedChipMatch", ChipItems = [Card()], Items = [], ShownTier = 0, HiddenCount = 3, NextTier = 1 });

        RenderDetails().Find("[data-match-counts]").TextContent.ShouldBe("Showing 1 match · 3 less likely hidden");
    }

    [Theory]
    [Trait("AC", "FEAT-022/US-5/S4")]
    [InlineData("abc")]
    [InlineData("-3")]
    [InlineData("1.5")]
    [InlineData("")]
    [InlineData("99999999999999999999")]
    public void Tiers_GarbageInTheAddress_IsTheDefaultList(string tier)
    {
        ListingReturns(Listing(author: true));
        TierReturns(0, Tiered(0, 1, 1, 85));

        RenderDetails(tier: tier).Find("[data-match-counts]").ShouldNotBeNull();

        _main.Verify(m => m.GetMatchesAsync(_id, 0, It.IsAny<CancellationToken>()), Times.Once);
        _main.Verify(m => m.GetMatchesAsync(_id, It.Is<int>(t => t != 0), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S4")]
    public void Tiers_ATierMainRefuses_FallsBackToTheDefaultList_WithOneMoreCall()
    {
        ListingReturns(Listing(author: true));
        _main.Setup(m => m.GetMatchesAsync(_id, 99, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingMatchesWire>.Failed(
            new MainFailure(400, null, new Dictionary<string, string[]> { ["tier"] = ["tier.invalid"] }, null, null, null)));
        TierReturns(0, Tiered(0, 3, 1, 85, 40));

        var cut = RenderDetails(tier: "99");

        cut.Find("[data-match-counts]").TextContent.ShouldContain("Showing 2 matches");
        _main.Verify(m => m.GetMatchesAsync(_id, 99, It.IsAny<CancellationToken>()), Times.Once);
        _main.Verify(m => m.GetMatchesAsync(_id, 0, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S4")]
    public async Task Tiers_DismissAndUndo_KeepTheRevealedTierInTheAddress()
    {
        ListingReturns(Listing(author: true));
        TierReturns(2, Tiered(2, 1, 3, 85, 25, 15));
        _main.Setup(m => m.DismissMatchAsync(_id, _counterpart, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<bool>.Success(true));
        _main.Setup(m => m.UndoDismissalAsync(_id, _counterpart, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<bool>.Success(true));

        await RenderDetails(tier: "2").Find("[data-ai-matches] form").SubmitAsync();
        Uri.ShouldContain($"/listings/{_id:D}?tier=2&dismissed={_counterpart:D}");

        await RenderDetails(dismissed: _counterpart.ToString("D"), tier: "2").Find("[data-match-messages] form").SubmitAsync();
        Uri.ShouldEndWith($"/listings/{_id:D}?tier=2#possible-matches");
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S13")]
    public void Tiers_ANonAuthor_GetsNoSection_AndNoCallWhateverTheTier()
    {
        ListingReturns(Listing(author: false));

        var cut = RenderDetails(tier: "3");

        cut.FindAll("[data-possible-matches]").ShouldBeEmpty();
        _main.Verify(m => m.GetMatchesAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }


    // ---- My listings badge ----

    private IRenderedComponent<MyListings> RenderMine(params MyListingWire[] items)
    {
        _main.Setup(m => m.GetMyListingsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<MyListingsWire>.Success(new MyListingsWire { Items = [.. items], Page = 1, PageSize = 20, Total = items.Length }));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/my/listings");
        return Render<MyListings>(p => p.AddCascadingValue(_http));
    }

    private static MyListingWire Mine(int newMatches) => new()
    {
        Id = _id,
        Title = "Lost cat - Antakalnis",
        Type = "Lost",
        Species = "Cat",
        Status = "Active",
        AreaText = "Vilnius",
        OccurredOn = new DateOnly(2026, 10, 14),
        NewMatchCount = newMatches,
    };

    [Theory]
    [Trait("AC", "FEAT-017/US-4/S2")]
    [InlineData(1, "1 possible match")]
    [InlineData(3, "3 possible matches")]
    public void MyListings_Badge_TextAndLabel(int count, string text)
    {
        var badge = RenderMine(Mine(count)).Find("[data-new-matches]");

        badge.TextContent.ShouldBe(text);
        badge.GetAttribute("aria-label").ShouldBe($"{text} for Lost cat - Antakalnis");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-4/S2")]
    public void MyListings_NoMatches_NoBadge()
    {
        RenderMine(Mine(0)).FindAll("[data-new-matches]").ShouldBeEmpty();
    }
}
