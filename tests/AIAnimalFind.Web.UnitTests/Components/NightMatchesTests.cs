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

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>FEAT-035 slice 3: the night block of the possible matches (top place, cards, the list of removed matches) and its rules.</summary>
public sealed class NightMatchesTests : WebTestContext
{
    private static readonly Guid _id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _photo = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");
    private static readonly Guid _chip = Guid.Parse("c7a1e3f2-5b94-4d08-a6c1-9e2d4f8b0a37");
    private static readonly Guid _ai1 = Guid.Parse("d1000000-0000-4000-8000-000000000001");
    private static readonly Guid _ai2 = Guid.Parse("d2000000-0000-4000-8000-000000000002");
    private static readonly Guid _gone = Guid.Parse("e1000000-0000-4000-8000-000000000003");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public NightMatchesTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        Services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero)));
        _http.RequestServices = new ServiceCollection().BuildServiceProvider();
        _main.Setup(m => m.GetContactEligibilityAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ContactEligibilityWire>.Success(new ContactEligibilityWire { State = "Available" }));
    }

    private static ListingDetailsWire Listing(bool author = true, string status = "Active", bool staff = false, bool withPoint = true, string species = "Cat", int photos = 1) => new()
    {
        Id = _id,
        Title = "Lost cat - Antakalnis",
        Type = "Lost",
        Species = species,
        Status = status,
        AreaText = "Vilnius, Antakalnis",
        ApproximateLocation = withPoint ? new ApproximateLocationWire(54.7233, 25.3327, 500) : null,
        OccurredOn = new DateOnly(2026, 10, 14),
        Photos = [.. Enumerable.Range(0, photos).Select(i => new PhotoWire(i == 0 ? _photo : Guid.NewGuid(), i))],
        Viewer = new ViewerWire(author, staff),
    };

    private static MatchCardWire Card(Guid id, string kind, int score, string title = "Found cat - Antakalnis", string[]? reasons = null, MatchContactWire? contact = null) => new()
    {
        ListingId = id,
        Kind = kind,
        Title = title,
        Type = "Found",
        Species = "Cat",
        OccurredOn = new DateOnly(2026, 10, 15),
        AreaText = "Vilnius, Antakalnis",
        ThumbnailPhotoId = Guid.Parse("b4e0f2d5-8c63-4a19-9f74-2d1e6b0c3f58"),
        ScorePercent = score,
        DistanceBand = "From1To5Km",
        DaysApart = 1,
        Reasons = [.. reasons ?? (kind == "Chip" ? ["SameMicrochip"] : ["SameSpecies", "SimilarAppearance"])],
        Contact = contact ?? new MatchContactWire { State = "Available" },
    };

    private void Listing_(ListingDetailsWire listing) =>
        _main.Setup(m => m.GetListingAsync(_id, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(listing));

    private void Matches(ListingMatchesWire wire) =>
        _main.Setup(m => m.GetMatchesAsync(_id, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingMatchesWire>.Success(wire));

    private IRenderedComponent<ListingDetails> Render(string? dismissed = null, bool signedIn = true)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(dismissed is null ? $"/listings/{_id:D}" : $"/listings/{_id:D}?dismissed={dismissed}");
        return Render<ListingDetails>(p => p.Add(c => c.Id, _id).AddCascadingValue(_http).AddCascadingValue(State(signedIn ? User() : Anonymous())));
    }

    private static ListingMatchesWire Wire(IEnumerable<MatchCardWire>? chips = null, IEnumerable<MatchCardWire>? ai = null, IEnumerable<MatchCardWire>? dismissed = null, bool dismissedAbsent = false) => new()
    {
        AnalysisState = "Analysed",
        ChipItems = [.. chips ?? []],
        Items = [.. ai ?? []],
        DismissedItems = dismissedAbsent ? null : [.. dismissed ?? []],
    };

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void Cards_HaveTheControlsInARowOfTheirOwn_SoThePillsNeverMoveThem()
    {
        Listing_(Listing());
        Matches(Wire(ai: [Card(_ai1, "Vector", 91), Card(_ai2, "Vector", 60, reasons: ["SameSpecies"]), Card(_gone, "Vector", 40, reasons: ["SameSpecies", "Nearby", "CloseInTime", "DifferentColour", "DifferentSize"])]));

        var cards = Render().FindAll(".nm-card");

        cards.Count.ShouldBe(2);
        cards.ShouldAllBe(card => card.LastElementChild!.ClassList.Contains("nm-act"));
        cards.ShouldAllBe(card => card.QuerySelector("div:not(.nm-act) > .nm-act") == null);
        cards.Select(card => card.QuerySelectorAll(".nm-chips li").Length).ShouldBe([1, 5]);
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-4")]
    [InlineData("Available")]
    [InlineData("Waiting")]
    [InlineData("CoolDown")]
    [InlineData("Exchanged")]
    [InlineData("Received")]
    public void Cards_EveryContactState_StaysInsideTheBottomRowOfTheCard(string state)
    {
        Listing_(Listing());
        var weaker = Card(_ai2, "Vector", 60, contact: new MatchContactWire
        {
            State = state,
            ConfirmedAt = state == "Available" ? null : new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero),
            AvailableAgainAt = new DateTimeOffset(2026, 10, 20, 8, 0, 0, TimeSpan.Zero),
            ReceivedRequestId = state == "Received" ? Guid.NewGuid() : null,
        });
        Matches(Wire(ai: [Card(_ai1, "Vector", 91), weaker]));

        var card = Render().Find(".nm-card");

        var row = card.QuerySelector(":scope > .nm-act")!;
        row.QuerySelector($"[data-contact-state={state.ToLowerInvariant()}]").ShouldNotBeNull();
        card.QuerySelectorAll("[data-contact-state]").ShouldAllBe(element => element.Closest(".nm-act") != null);
        // Nothing of the contact controls stands outside the bottom row: text, links, forms and buttons are all inside it.
        card.QuerySelectorAll("[data-contact-state] *, [data-match-actions] form").ShouldAllBe(element => element.Closest(".nm-act") != null);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void SiteCss_Controls_TopButtonsAreEquallyWide_CardsHaveAtMostTwoColumns_AndATwoLineTitle()
    {
        var css = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css")).Replace("\r\n", "\n", StringComparison.Ordinal);

        css.ShouldContain("grid-template-columns: repeat(auto-fit, minmax(min(100%, max(19rem, 40%)), 1fr));");
        css.ShouldContain(".nm-top .nm-act {\n  display: grid;\n  grid-template-columns: minmax(0, max-content);\n  justify-items: stretch;");
        css.ShouldContain(".nm-card a > strong {\n  display: -webkit-box;");
        css.ShouldContain("-webkit-line-clamp: 2;");
        css.ShouldContain(".nm-card .nm-act:has(.match-confirm[open]) {\n  grid-template-columns: minmax(0, 1fr);");
        css.ShouldContain(".nm-act .match-confirm > form {\n  margin-top: var(--s3);");
        // The line above the buttons runs over the whole card; only the buttons keep a limit (two columns of at most 17 rem).
        css.ShouldContain("grid-template-columns: repeat(auto-fit, minmax(12.75rem, 17rem));");
        css.ShouldContain("  padding-top: var(--s3);\n  border-top: 1px solid var(--line);\n  justify-content: start;");
        css.ShouldNotContain("max-width: 34rem;");
        // The room for the pills is reserved only when two cards stand side by side.
        css.ShouldContain(".nm-rest:has(.nm-card + .nm-card) .nm-chips {\n    min-height: 100px;");
        css.ShouldNotContain("\n  .nm-card .nm-chips {");
        // "Show less likely matches": a gap above and the outlined button on dark.
        css.ShouldContain(".nm-more {\n  margin: var(--s5) 0 0;");
        css.ShouldContain(".nm-more .button {\n  background: transparent;\n  color: var(--on-ink);\n  border: 2px solid var(--on-ink-muted);");
    }

    // ---- the top place

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void Top_IsTheFirstChipMatch_TheOthersAreCards_AndTheAiGroupKeepsItsHeading()
    {
        Listing_(Listing());
        Matches(Wire([Card(_chip, "Chip", 100)], [Card(_ai1, "Vector", 91), Card(_ai2, "Vector", 40)]));

        var cut = Render();

        cut.FindAll("[data-chip-matches] .nm-top").Count.ShouldBe(1);
        cut.FindAll("[data-ai-matches] .nm-top").ShouldBeEmpty();
        cut.FindAll("[data-ai-matches] .nm-card").Count.ShouldBe(2);
        cut.Find("[data-ai-heading]").TextContent.ShouldBe("AI suggestions - may be wrong");
        cut.Find(".nm-top [data-score]").TextContent.ShouldBe("100%");
        cut.FindAll(".nm-card [data-score]").Select(s => s.TextContent).ShouldBe(["91%", "40%"]);
        cut.FindAll(".nm-card [data-score]")[1].ClassList.ShouldContain("weak");
        cut.FindAll(".nm-card [data-score]")[0].ClassList.ShouldNotContain("weak");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void Top_WithoutChipMatches_IsTheFirstAiSuggestion()
    {
        Listing_(Listing());
        Matches(Wire(ai: [Card(_ai1, "Vector", 91), Card(_ai2, "Vector", 60)]));

        var cut = Render();

        cut.FindAll("[data-chip-matches]").ShouldBeEmpty();
        cut.FindAll("[data-ai-matches] .nm-top").Count.ShouldBe(1);
        cut.Find("[data-ai-matches] .nm-top h3 a").GetAttribute("href").ShouldBe($"/listings/{_ai1:D}");
        cut.FindAll("[data-ai-matches] .nm-card").Count.ShouldBe(1);
        cut.Find("[data-ai-matches] .nm-card a").GetAttribute("href").ShouldBe($"/listings/{_ai2:D}");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void Top_ShowsYourPhotoAndTheMatchWithTheRing_AndWithoutAPhotoThePlaceholder()
    {
        Listing_(Listing());
        Matches(Wire(ai: [Card(_ai1, "Vector", 98)]));

        var cut = Render();

        var figures = cut.FindAll(".nm-top figure");
        figures[0].QuerySelector("img")!.GetAttribute("src").ShouldBe($"/listing-photos/{_id:D}/{_photo:D}/thumb");
        figures[0].QuerySelector("figcaption")!.TextContent.ShouldBe("Your listing");
        figures[1].QuerySelector("figcaption")!.TextContent.ShouldBe("Found");
        var ring = cut.Find(".nm-top svg.nm-ring");
        ring.GetAttribute("role").ShouldBe("img");
        ring.GetAttribute("aria-label").ShouldBe("98% match");
        ring.TextContent.ShouldBe("98%");
        ring.QuerySelector("circle[stroke-dasharray]")!.GetAttribute("stroke-dasharray").ShouldBe("98 100");
        ring.QuerySelector("circle[stroke-dasharray]")!.GetAttribute("pathLength").ShouldBe("100");
        cut.Markup.ShouldNotContain("style=");

        Listing_(Listing(photos: 0));
        Render().Find(".nm-top figure .no-photo").TextContent.ShouldContain("No photo");
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-4")]
    [InlineData(-5, "0")]
    [InlineData(0, "0")]
    [InlineData(7, "7")]
    [InlineData(100, "100")]
    [InlineData(250, "100")]
    public void Ring_ClampsTheScoreTo0To100(int score, string shown)
    {
        MatchRing.Clamp(score).ToString(System.Globalization.CultureInfo.InvariantCulture).ShouldBe(shown);

        var cut = Render<MatchRing>(p => p.Add(r => r.Percent, score));

        cut.Find("svg").TextContent.ShouldBe(shown + "%");
        cut.Find("circle[stroke-dasharray]").GetAttribute("stroke-dasharray").ShouldBe(shown + " 100");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void Chips_AreWordsWithAnIcon_AndTheNegativeOnesAreMarked_AnUnknownCodeIsIgnored()
    {
        Listing_(Listing());
        Matches(Wire(ai: [Card(_ai1, "Vector", 52, reasons: ["SameSpecies", "DifferentColour", "FromTheFuture"])]));

        var chips = Render().FindAll(".nm-top .nm-chips li");

        chips.Select(li => li.TextContent).ShouldBe(["Same species", "Different colour"]);
        chips[0].ClassList.ShouldNotContain("no");
        chips[1].ClassList.ShouldContain("no");
        chips.ShouldAllBe(li => li.QuerySelector("svg.reason-icon") != null);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void TheCards_NeverCarryAChipNumberAnExactPointOrAContact()
    {
        Listing_(Listing());
        Matches(Wire([Card(_chip, "Chip", 100)], [Card(_ai1, "Vector", 70)]));

        var markup = Render().Find("[data-possible-matches]").OuterHtml;

        markup.ShouldNotContain("mailto:");
        markup.ShouldNotContain("985112345678901");
        markup.ShouldNotContain("data-exact");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void Actions_StayOnBothTheTopAndTheCards_WithTheirFormNames()
    {
        Listing_(Listing());
        Matches(Wire(ai: [Card(_ai1, "Vector", 91), Card(_ai2, "Vector", 60)]));

        var cut = Render();

        cut.FindAll(".nm-act [data-confirm-panel]").Count.ShouldBe(2);
        cut.FindAll(".nm-act > form button[type=submit]").Select(b => b.TextContent).ShouldBe(["Not the same animal", "Not the same animal"]);
        cut.FindAll("[data-contact-state=available]").Count.ShouldBe(2);
    }

    // ---- the list of removed matches (US-4)

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void Dismissed_WhenPresent_IsACollapsedListWithAPutBackFormPerRow()
    {
        Listing_(Listing());
        Matches(Wire(ai: [Card(_ai1, "Vector", 91)], dismissed: [Card(_gone, "Vector", 98, "Lost dog - Vilnius")]));

        var cut = Render();

        var list = cut.Find("details.nm-out");
        list.HasAttribute("open").ShouldBeFalse();
        list.QuerySelector("summary")!.TextContent.ShouldBe("Not the same animal (1)");
        var row = list.QuerySelector("li")!;
        row.TextContent.ShouldContain("Lost dog - Vilnius");
        row.TextContent.ShouldContain("98%");
        row.QuerySelector("a")!.GetAttribute("href").ShouldBe($"/listings/{_gone:D}");
        row.QuerySelector("button[type=submit]")!.TextContent.ShouldBe("Put back");
        cut.FindAll("[data-dismissed-item] [data-contact-state], [data-dismissed-item] [data-confirm-panel]").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-4")]
    [InlineData(true)]
    [InlineData(false)]
    public void Dismissed_NullOrEmpty_StaysHidden(bool absent)
    {
        Listing_(Listing());
        Matches(Wire(ai: [Card(_ai1, "Vector", 91)], dismissedAbsent: absent));

        var cut = Render();

        cut.FindAll("details.nm-out, [data-dismissed-list]").ShouldBeEmpty();
        cut.FindAll("[data-possible-matches]").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public async Task PutBack_PostsTheExistingUndo_AndReturnsToTheBlock()
    {
        Listing_(Listing());
        Matches(Wire(ai: [Card(_ai1, "Vector", 91)], dismissed: [Card(_gone, "Vector", 98)]));
        _main.Setup(m => m.UndoDismissalAsync(_id, _gone, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<bool>.Success(true));
        var cut = Render();

        // The form name is not in the markup bUnit renders: pin it in the source, like the confirm forms.
        var source = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Listings", "PossibleMatches.razor"));
        source.ShouldContain("FormName=\"@PutBackFormName(gone.ListingId)\"");
        source.ShouldContain("$\"put-back-{counterpart:N}\"");
        await cut.Find("[data-dismissed-item] form").SubmitAsync();

        _main.Verify(m => m.UndoDismissalAsync(_id, _gone, It.IsAny<CancellationToken>()), Times.Once);
        Services.GetRequiredService<NavigationManager>().Uri.ShouldEndWith($"/listings/{_id:D}#possible-matches");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void RemovedNotice_WithTheList_ShowsTheTitleAndPercentage_AndIsHiddenWhenTheIdIsNotInIt()
    {
        Listing_(Listing());
        Matches(Wire(ai: [Card(_ai1, "Vector", 91)], dismissed: [Card(_gone, "Vector", 98, "Lost dog - Vilnius")]));

        var shown = Render(_gone.ToString("D"));
        shown.Find(".nm-undo").TextContent.ShouldContain("Removed from the list");
        shown.Find(".nm-undo").TextContent.ShouldContain("Lost dog - Vilnius, 98%");
        shown.Find(".nm-undo form button").TextContent.ShouldBe("Undo");

        var putBack = Render(Guid.NewGuid().ToString("D"));
        putBack.FindAll(".nm-undo, [data-dismissed]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void RemovedNotice_WithoutTheField_IsThePlainTextOfBefore()
    {
        Listing_(Listing());
        Matches(Wire(ai: [Card(_ai1, "Vector", 91)], dismissedAbsent: true));

        var cut = Render(_gone.ToString("D"));

        cut.Find("[data-dismissed]").TextContent.ShouldBe(UiText.RemovedFromList);
        cut.Find(".nm-undo form button").TextContent.ShouldBe("Undo");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void RemovedNotice_WithAnEmptyList_IsHidden()
    {
        Listing_(Listing());
        Matches(Wire(ai: [Card(_ai1, "Vector", 91)]));

        Render(_gone.ToString("D")).FindAll(".nm-undo").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void NoMatches_ShowTheEmptyState_WithTheOldText()
    {
        Listing_(Listing());
        Matches(Wire());

        var cut = Render();

        cut.Find(".nm-empty [data-no-matches]").TextContent.ShouldBe(UiText.NoLikelyMatches);
        cut.FindAll(".nm-top").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void Unavailable_KeepsTheNoticeInsideTheBlock()
    {
        Listing_(Listing());
        _main.Setup(m => m.GetMatchesAsync(_id, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingMatchesWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout)));

        Render().Find("[data-possible-matches] [data-unavailable]").TextContent.ShouldBe(UiText.AnalysisUnavailable);
    }

    // ---- who sees what (authorization at page level)

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void OnlyTheAuthor_SeesTheMatches_AndTheNearbyCallIsNotMade()
    {
        Listing_(Listing(author: true));
        Matches(Wire());

        var cut = Render();

        cut.FindAll("[data-possible-matches]").Count.ShouldBe(1);
        cut.FindAll("[data-nearby]").ShouldBeEmpty();
        Nearby.Asked.ShouldBe(0);
        _main.Verify(m => m.GetMatchesAsync(_id, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-5")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void VisitorOtherUserAndStaff_SeeNearby_AndTheMatchesCallIsNeverMade(bool signedIn, bool staff)
    {
        Listing_(Listing(author: false, staff: staff));
        Nearby.Items = [Neighbour()];

        var cut = Render(signedIn: signedIn);

        cut.FindAll("[data-nearby]").Count.ShouldBe(1);
        cut.FindAll("[data-possible-matches]").ShouldBeEmpty();
        Nearby.Asked.ShouldBe(1);
        Nearby.LastExcluded.ShouldBe(_id);
        Nearby.LastSpecies.ShouldBe("Cat");
        Nearby.LastLocation.ShouldBe(new ApproximateLocationWire(54.7233, 25.3327, 500));
        _main.Verify(m => m.GetMatchesAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-5")]
    [InlineData("Closed", true)]
    [InlineData("Removed", true)]
    [InlineData("Active", false)]
    public void Nearby_IsOnlyForAnActiveListingWithAPublicPoint(string status, bool withPoint)
    {
        Listing_(Listing(author: false, status: status, withPoint: withPoint));
        Nearby.Items = [Neighbour()];

        var cut = Render(signedIn: false);

        cut.FindAll("[data-nearby]").ShouldBeEmpty();
        Nearby.Asked.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-5")]
    public void Nearby_WithNothingToShow_RendersNoBlock()
    {
        Listing_(Listing(author: false));

        var cut = Render(signedIn: false);

        cut.FindAll("[data-nearby], .near-head").ShouldBeEmpty();
        cut.FindAll("h2").Any(h => h.TextContent.Contains("near here", StringComparison.Ordinal)).ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-5")]
    [InlineData("Dog", "Other dogs near here")]
    [InlineData("Cat", "Other cats near here")]
    [InlineData("Bird", "Other animals near here")]
    [InlineData("Other", "Other animals near here")]
    public void Nearby_HeadingFollowsTheSpecies_AndBrowseAllIsTheSearchAroundThePublicPoint(string species, string heading)
    {
        Listing_(Listing(author: false, species: species));
        Nearby.Items = [Neighbour(), Neighbour()];

        var cut = Render(signedIn: false);

        cut.Find("[data-nearby] h2").TextContent.ShouldBe(heading);
        var href = cut.Find("[data-nearby-browse]").GetAttribute("href")!;
        href.ShouldStartWith($"/listings?species={species}&lat=54.723&lon=25.333&radiusKm=10");
        href.ShouldNotContain("54.7233");
        cut.Find("[data-nearby-browse]").TextContent.ShouldBe("Browse all");
        cut.FindAll("[data-nearby-list] li.poster-card").Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-5")]
    public void Nearby_CardsCarryOnlyThePublicCardFields()
    {
        Listing_(Listing(author: false));
        Nearby.Items = [RecentListings.PublicCard(new ListingSummaryWire { Id = Guid.NewGuid(), Title = "Lost cat - Karoliniskes", Type = "Lost", Species = "Cat", AreaText = "Vilnius", OccurredOn = new DateOnly(2026, 10, 1), ApproxDistanceKm = 1.2 })];

        var card = Render(signedIn: false).Find("[data-nearby] li.poster-card");

        card.TextContent.ShouldContain("Lost cat - Karoliniskes");
        card.QuerySelector("[data-distance]").ShouldBeNull();
    }

    private static ListingSummaryWire Neighbour() => new()
    {
        Id = Guid.NewGuid(),
        Title = "Found cat - Naujamiestis",
        Type = "Found",
        Species = "Cat",
        AreaText = "Vilnius",
        OccurredOn = new DateOnly(2026, 10, 2),
    };
}
