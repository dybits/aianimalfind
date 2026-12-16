using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Listings;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>FEAT-029 T12: the contact state and the confirm form on the match cards of the author's listing page.</summary>
public sealed class ConfirmMatchCardTests : WebTestContext
{
    private static readonly Guid _id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _counterpart = Guid.Parse("c7a1e3f2-5b94-4d08-a6c1-9e2d4f8b0a37");
    private static readonly Guid _other = Guid.Parse("d8b2f4a3-6ca5-4e19-b7d2-0f3e5a9c1b48");
    private static readonly Guid _request = Guid.Parse("cccccccc-0000-0000-0000-0000000000aa");
    private static readonly DateTimeOffset _confirmed = new(2026, 10, 12, 9, 0, 0, TimeSpan.Zero);

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public ConfirmMatchCardTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        Services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero)));
        _http.RequestServices = new ServiceCollection().BuildServiceProvider();
        _main.Setup(m => m.GetListingAsync(_id, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(Listing()));
    }

    private static ListingDetailsWire Listing() => new()
    {
        Id = _id,
        Title = "Lost cat - Antakalnis",
        Type = "Lost",
        Species = "Cat",
        Status = "Active",
        AreaText = "Vilnius, Antakalnis",
        ApproximateLocation = new ApproximateLocationWire(54.7233, 25.3327, 500),
        OccurredOn = new DateOnly(2026, 10, 14),
        HasChip = true,
        Photos = [],
        Viewer = new ViewerWire(true, false),
        ChipNumber = "985112345678901",
        ExactLocation = new ExactLocationWire(54.723412, 25.332198),
    };

    private static MatchCardWire Card(Guid? id = null, string type = "Found", string? state = "Available", DateTimeOffset? confirmedAt = null, DateTimeOffset? againAt = null, Guid? received = null) => new()
    {
        ListingId = id ?? _counterpart,
        Kind = "Chip",
        Title = "Found cat - Antakalnis",
        Type = type,
        Species = "Cat",
        OccurredOn = new DateOnly(2026, 10, 15),
        AreaText = "Vilnius, Antakalnis",
        ScorePercent = 100,
        DistanceBand = "From1To5Km",
        DaysApart = 1,
        Reasons = ["SameMicrochip"],
        Contact = state is null ? null : new MatchContactWire { State = state, ConfirmedAt = confirmedAt, AvailableAgainAt = againAt, ReceivedRequestId = received },
    };

    private void Matches(params MatchCardWire[] chip) =>
        _main.Setup(m => m.GetMatchesAsync(_id, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingMatchesWire>.Success(new ListingMatchesWire { AnalysisState = "Analysed", ChipItems = [.. chip], Items = [] }));

    private void PostWithConsent(bool consent)
    {
        _http.Request.Method = HttpMethods.Post;
        _http.Request.ContentType = "application/x-www-form-urlencoded";
        _http.Request.Form = new FormCollection(consent ? new Dictionary<string, StringValues> { ["consent"] = "true" } : []);
    }

    private IRenderedComponent<ListingDetails> RenderDetails(string? confirmed = null, string? already = null)
    {
        var query = string.Join("&", new[] { confirmed is null ? null : $"confirmed={confirmed}", already is null ? null : $"already={already}" }.Where(part => part is not null));
        Services.GetRequiredService<NavigationManager>().NavigateTo(query.Length == 0 ? $"/listings/{_id:D}" : $"/listings/{_id:D}?{query}");
        return Render<ListingDetails>(p => p.Add(c => c.Id, _id).AddCascadingValue(_http));
    }

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    // ---- the states ----

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public void Available_OwnLost_OffersThisIsMyPet_WithTheFinderConsent_AndTheDismissForm()
    {
        Matches(Card());

        var cut = RenderDetails();

        var panel = cut.Find("[data-confirm-panel]");
        panel.HasAttribute("open").ShouldBeFalse();
        panel.QuerySelector("summary")!.TextContent.ShouldBe("This is my pet");
        panel.QuerySelector("label")!.TextContent.ShouldBe("I agree to share my e-mail address if the finder accepts");
        panel.QuerySelector("input[type=checkbox]")!.GetAttribute("name").ShouldBe("consent");
        panel.QuerySelector("input[type=checkbox]")!.HasAttribute("checked").ShouldBeFalse();
        panel.QuerySelector(".hint")!.TextContent.ShouldBe("Only your e-mail address is shared, and only if they accept. Your listing \"Lost cat - Antakalnis\" is shown to them.");
        cut.FindAll("[data-chip-matches] form").Count.ShouldBe(2);
        cut.Find("[data-chip-matches]").TextContent.ShouldContain(UiText.NotTheSameAnimal);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public void Available_OwnFound_OffersThisIsThePetIFound_WithTheOwnerConsent()
    {
        Matches(Card(type: "Lost"));

        var panel = RenderDetails().Find("[data-confirm-panel]");

        panel.QuerySelector("summary")!.TextContent.ShouldBe("This is the pet I found");
        panel.QuerySelector("label")!.TextContent.ShouldBe("I agree to share my e-mail address if the owner accepts");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S6")]
    public void ConfirmedEarlier_ShowsTheDate_OffersSendAgain_AndHidesTheDismissForm()
    {
        Matches(Card(confirmedAt: _confirmed));

        var cut = RenderDetails();

        cut.Find("[data-confirmed-earlier]").TextContent.ShouldBe("You said this is your pet on 12 October 2026. No answer yet or not accepted.");
        cut.Find("[data-confirm-summary]").TextContent.ShouldBe("Send again");
        cut.FindAll("[data-chip-matches] form").Count.ShouldBe(1);
        cut.Find("[data-chip-matches]").TextContent.ShouldNotContain(UiText.NotTheSameAnimal);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S2")]
    public void ConfirmedEarlier_ForAFinder_UsesTheFoundWording()
    {
        Matches(Card(type: "Lost", confirmedAt: _confirmed));

        RenderDetails().Find("[data-confirmed-earlier]").TextContent.ShouldStartWith("You said this is the pet you found on 12 October 2026.");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S5")]
    public void Waiting_WithTheDate_ShowsTheSentence_WithoutAnyControl_AndWithoutTheDismissForm()
    {
        Matches(Card(state: "Waiting", confirmedAt: _confirmed));

        var cut = RenderDetails();

        cut.Find("[data-contact-state=waiting]").TextContent.ShouldBe("You said this is your pet on 12 October 2026.");
        cut.FindAll("[data-confirm-panel]").ShouldBeEmpty();
        cut.FindAll("[data-chip-matches] form").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S13")]
    public void Waiting_WithoutADate_SaysYouAlreadyAskedToShareEmails_AndKeepsTheDismissForm()
    {
        Matches(Card(state: "Waiting"));

        var cut = RenderDetails();

        cut.Find("[data-contact-state=waiting]").TextContent.ShouldBe("You already asked to share e-mails.");
        cut.FindAll("[data-chip-matches] form").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S6")]
    public void CoolDown_ShowsTheConfirmedSentence_AndTheTimeToTryAgain_WithNoControl()
    {
        Matches(Card(state: "CoolDown", confirmedAt: _confirmed, againAt: new DateTimeOffset(2026, 10, 15, 14, 30, 0, TimeSpan.Zero)));

        var cut = RenderDetails();

        var state = cut.Find("[data-contact-state=cooldown]");
        state.TextContent.ShouldContain("You said this is your pet on 12 October 2026.");
        state.QuerySelector("[data-try-again]")!.TextContent.ShouldBe("Try again after 15 October 2026, 14:30 UTC.");
        cut.FindAll("[data-confirm-panel]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S8")]
    public void Exchanged_SaysEmailAddressesWereExchanged_AndOffersNoConfirmControl()
    {
        Matches(Card(state: "Exchanged", confirmedAt: _confirmed));

        var cut = RenderDetails();

        cut.Find("[data-contact-state=exchanged]").TextContent.ShouldBe("E-mail addresses were exchanged.");
        cut.FindAll("[data-confirm-panel]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S7")]
    public void Received_SaysTheOtherPersonMarkedItAndLinksToTheirRequest()
    {
        Matches(Card(state: "Received", received: _request));

        var cut = RenderDetails();

        var state = cut.Find("[data-contact-state=received]");
        state.QuerySelector("p")!.TextContent.ShouldBe("The other person already marked this as a match.");
        var link = state.QuerySelector("a[data-answer-request]")!;
        link.GetAttribute("href").ShouldBe($"/my/contact-requests/{_request:D}");
        link.TextContent.ShouldBe("Answer their request");
        cut.FindAll("[data-confirm-panel]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S3")]
    public void AnOlderMainWithoutAContactState_ShowsOnlyTheDismissForm()
    {
        Matches(Card(state: null));

        var cut = RenderDetails();

        cut.FindAll("[data-confirm-panel]").ShouldBeEmpty();
        cut.FindAll("[data-contact-state]").ShouldBeEmpty();
        cut.FindAll("[data-chip-matches] form").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S15")]
    public void AStateThisClientDoesNotKnow_ShowsNoControl()
    {
        Matches(Card(state: "SomethingNew"));

        var cut = RenderDetails();

        cut.FindAll("[data-confirm-panel]").ShouldBeEmpty();
        cut.FindAll("[data-contact-state]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S15")]
    public void TheRedirectPageCard_HasNoContactControls_EvenWhenTheCardCarriesAState()
    {
        var cut = Render<MatchCard>(p => p.Add(c => c.Card, Card()));

        cut.FindAll("[data-confirm-panel]").ShouldBeEmpty();
        cut.FindAll("form").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public void TwoCards_GetTwoDifferentFormNamesAndFieldIds()
    {
        Matches(Card(), Card(_other));

        var cut = RenderDetails();

        MatchConfirmTexts.ConfirmFormName(_counterpart).ShouldBe($"confirm-match-{_counterpart:N}");
        MatchConfirmTexts.ConfirmFormName(_counterpart).ShouldNotBe(MatchConfirmTexts.ConfirmFormName(_other));
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Listings", "MatchContactControls.razor")).ShouldContain("FormName=\"@MatchConfirmTexts.ConfirmFormName(Card.ListingId)\"");
        cut.FindAll("[data-confirm-panel] form").Count.ShouldBe(2);
        cut.FindAll("[data-confirm-panel] input[type=checkbox]").Select(input => input.Id).Distinct().Count().ShouldBe(2);
        cut.FindAll("[data-confirm-panel] form").ShouldAllBe(form => form.HasAttribute("data-submit-once"));
    }

    // ---- posting ----

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S4")]
    public async Task Post_WithoutConsent_CallsNothing_OpensThePanel_ShowsTheFieldError_AndFocusesTheSummary()
    {
        Matches(Card());
        PostWithConsent(false);
        var cut = RenderDetails();

        await cut.Find("[data-confirm-panel] form").SubmitAsync();

        _main.Verify(m => m.ConfirmMatchAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        cut.Find("[data-confirm-panel]").HasAttribute("open").ShouldBeTrue();
        cut.Find(".field-error").TextContent.ShouldContain("Please agree to share your e-mail if the finder accepts.");
        cut.Find("[data-focus-on-load] .error-summary").TextContent.ShouldContain("Please agree to share your e-mail if the finder accepts.");
        cut.Find("input[type=checkbox]").GetAttribute("aria-invalid").ShouldBe("true");
        cut.Find("input[type=checkbox]").GetAttribute("aria-describedby")!.ShouldContain("consent-error");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public async Task Post_WithConsent_SendsTheConsentAndItsVersion_AndRedirectsToTheListing_WithTheConfirmedMarker()
    {
        Matches(Card());
        PostWithConsent(true);
        _main.Setup(m => m.ConfirmMatchAsync(_id, _counterpart, true, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<MatchConfirmationWire>.Success(new MatchConfirmationWire { Status = "Sent", RequestId = _request, ConfirmedAt = _confirmed }));
        var cut = RenderDetails();

        await cut.Find("[data-confirm-panel] form").SubmitAsync();

        _main.Verify(m => m.ConfirmMatchAsync(_id, _counterpart, true, MatchConfirmTexts.ConsentVersion, It.IsAny<CancellationToken>()), Times.Once);
        Uri.ShouldContain($"/listings/{_id:D}?confirmed={_counterpart:D}");
        Uri.ShouldEndWith("#possible-matches");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S5")]
    public async Task Post_AlreadyConfirmed_RedirectsWithTheAlreadyMarker()
    {
        Matches(Card());
        PostWithConsent(true);
        _main.Setup(m => m.ConfirmMatchAsync(_id, _counterpart, true, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<MatchConfirmationWire>.Success(new MatchConfirmationWire { Status = "AlreadyConfirmed", ConfirmedAt = _confirmed }));
        var cut = RenderDetails();

        await cut.Find("[data-confirm-panel] form").SubmitAsync();

        Uri.ShouldContain($"?already={_counterpart:D}");
        Uri.ShouldNotContain("confirmed=");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public void AfterTheRedirect_TheLiveRegionSaysSent_WithTheOtherPersonsRole()
    {
        Matches(Card(state: "Waiting", confirmedAt: _confirmed));

        var cut = RenderDetails(confirmed: _counterpart.ToString("D"));

        var region = cut.Find("[data-match-messages]");
        region.GetAttribute("role").ShouldBe("status");
        region.GetAttribute("aria-live").ShouldBe("polite");
        region.QuerySelector("[data-confirmed-message]")!.TextContent.ShouldBe("Sent. The finder has 7 days to answer.");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S5")]
    public void AfterTheRedirect_AlreadyConfirmed_SaysTheFirstDate()
    {
        Matches(Card(state: "Waiting", confirmedAt: _confirmed));

        RenderDetails(already: _counterpart.ToString("D")).Find("[data-confirmed-message]").TextContent.ShouldBe("You already confirmed this on 12 October 2026.");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S5")]
    public void AMarkerThatIsNotAGuidOrNotACard_ShowsNothing()
    {
        Matches(Card(state: "Waiting", confirmedAt: _confirmed));

        RenderDetails(confirmed: "<script>").FindAll("[data-confirmed-message]").ShouldBeEmpty();
        RenderDetails(already: _other.ToString("D")).FindAll("[data-confirmed-message]").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-029/US-1/S9")]
    [InlineData(409, "contact-cooldown", "Try again after")]
    [InlineData(409, "contact-request-open", "You already have an open request for this listing.")]
    [InlineData(409, "listing-not-contactable", "This listing is no longer accepting contact.")]
    [InlineData(409, "match-dismissed", "Undo that first.")]
    [InlineData(404, "match-not-found", "This match is no longer available.")]
    [InlineData(403, "email-not-verified", "Verify your e-mail first")]
    [InlineData(429, "contact-daily-limit", "Daily limit reached")]
    public async Task Post_Refused_RendersTheMappedText_AndKeepsThePanelOpen(int status, string code, string expected)
    {
        Matches(Card());
        PostWithConsent(true);
        _main.Setup(m => m.ConfirmMatchAsync(_id, _counterpart, true, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<MatchConfirmationWire>.Failed(new MainFailure(status, code, MainFailure.NoFieldErrors, null, null, null, new DateTimeOffset(2026, 10, 15, 14, 30, 0, TimeSpan.Zero))));
        var cut = RenderDetails();

        await cut.Find("[data-confirm-panel] form").SubmitAsync();

        cut.Find("[data-focus-on-load] .error-summary").TextContent.ShouldContain(expected);
        cut.Find("[data-confirm-panel]").HasAttribute("open").ShouldBeTrue();
        Uri.ShouldNotContain("confirmed=");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S7")]
    public async Task Post_RefusedBecauseTheOtherPersonAlreadyMarked_LinksToTheirRequest()
    {
        Matches(Card());
        PostWithConsent(true);
        _main.Setup(m => m.ConfirmMatchAsync(_id, _counterpart, true, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<MatchConfirmationWire>.Failed(new MainFailure(409, "match-request-received", MainFailure.NoFieldErrors, null, null, null, null, _request)));
        var cut = RenderDetails();

        await cut.Find("[data-confirm-panel] form").SubmitAsync();

        cut.Find("[data-focus-on-load]").TextContent.ShouldContain("The other person already marked this as a match.");
        cut.Find("a[data-answer-request]").GetAttribute("href").ShouldBe($"/my/contact-requests/{_request:D}");
    }

    [Fact]
    [Trait("AC", "FEAT-029/BR-8")]
    public async Task Dismiss_RefusedBecauseThePairWasConfirmed_SaysSo()
    {
        Matches(Card());
        _main.Setup(m => m.DismissMatchAsync(_id, _counterpart, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<bool>.Failed(new MainFailure(409, "match-confirmed", MainFailure.NoFieldErrors, null, null, null)));
        var cut = RenderDetails();

        var forms = cut.FindAll("[data-chip-matches] form");
        await forms[^1].SubmitAsync();

        cut.Find("[data-action-message]").TextContent.ShouldBe("You already said this is a match, so it cannot be hidden.");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S5")]
    public void AMarkerForACardThatWasNeverConfirmed_ClaimsNothing()
    {
        Matches(Card(state: "Available"));

        RenderDetails(confirmed: _counterpart.ToString("D")).FindAll("[data-confirmed-message]").ShouldBeEmpty();
        RenderDetails(already: _counterpart.ToString("D")).FindAll("[data-confirmed-message]").ShouldBeEmpty();
    }
}
