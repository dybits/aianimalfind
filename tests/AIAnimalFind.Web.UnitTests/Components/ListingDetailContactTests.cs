using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The contact part of the listing page (T32): the button and its sentences for every eligibility state, a visitor, the author and the outages.</summary>
public sealed class ListingDetailContactTests : WebTestContext
{
    private static readonly Guid _listingId = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public ListingDetailContactTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        MainClientDefaults.NoMatches(_main);
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private static ListingDetailsWire Listing(bool author = false, string status = "Active", bool staff = false) => new()
    {
        Id = _listingId,
        Title = "Found cat - Antakalnis",
        Type = "Found",
        Species = "Cat",
        Status = status,
        AreaText = "Vilnius, Antakalnis",
        OccurredOn = new DateOnly(2026, 10, 14),
        Viewer = new ViewerWire(author, staff),
        Version = author ? "AAAAAAAAB9E=" : null,
    };

    private void Eligibility(string state, DateTimeOffset? sentAt = null, DateTimeOffset? again = null) =>
        _main.Setup(m => m.GetContactEligibilityAsync(_listingId, Any)).ReturnsAsync(MainResult<ContactEligibilityWire>.Success(
            new ContactEligibilityWire { State = state, OpenRequestSentAt = sentAt, AvailableAgainAt = again, DailyLimit = 10 }));

    private IRenderedComponent<ListingDetails> RenderPage(ListingDetailsWire listing, bool signedIn = true)
    {
        _main.Setup(m => m.GetListingAsync(_listingId, Any)).ReturnsAsync(MainResult<ListingDetailsWire>.Success(listing));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}");
        return Render<ListingDetails>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http).AddCascadingValue(State(signedIn ? User() : Anonymous())));
    }

    private void VerifyNoEligibilityCall() => _main.Verify(m => m.GetContactEligibilityAsync(It.IsAny<Guid>(), Any), Times.Never);

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S1")]
    public void Available_ShowsTheContactButtonToTheForm_AndTheSharingHint()
    {
        Eligibility("Available");

        var cut = RenderPage(Listing());

        var button = cut.Find("a[data-contact-button]");
        button.TextContent.ShouldBe("Contact the finder");
        button.GetAttribute("href").ShouldBe($"/listings/{_listingId:D}/contact");
        button.ClassList.ShouldContain("button");
        cut.Find("[data-contact-section] .hint").TextContent.ShouldBe("Your e-mail address is shared only if the finder accepts.");
        cut.Find("[data-contact-section] h2").TextContent.ShouldBe("Contact");
        cut.Markup.ShouldNotContain("coming soon", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S5")]
    public void NoEligibleListing_SaysToPublishFirst_WithTheLink()
    {
        Eligibility("NoEligibleListing");

        var cut = RenderPage(Listing());

        cut.Find("[data-contact-state=NoEligibleListing]").TextContent.ShouldBe("To contact the finder, first publish your own listing.");
        var link = cut.Find("a[data-create-listing]");
        link.TextContent.ShouldBe("Create a listing");
        link.GetAttribute("href").ShouldBe("/listings/new");
        cut.FindAll("a[data-contact-button]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S8")]
    public void RequestOpen_ReplacesTheButtonWithTheSentDate()
    {
        Eligibility("RequestOpen", sentAt: new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero));

        var cut = RenderPage(Listing());

        cut.Find("[data-contact-state=RequestOpen]").TextContent.ShouldBe("Request sent on 28 October 2026.");
        cut.Find("a[href='/my/contact-requests?box=sent']").ShouldNotBeNull();
        cut.FindAll("a[data-contact-button]").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-1/S8")]
    [Trait("AC", "FEAT-011/US-1/S9")]
    [Trait("AC", "FEAT-011/US-1/S11")]
    [Trait("AC", "FEAT-011/US-1/S13")]
    [InlineData("CoolDown", "You can send a new request for this listing after 29 October 2026, 14:30 UTC.")]
    [InlineData("DailyLimit", "Daily limit reached (10). Try again after 29 October 2026, 14:30 UTC.")]
    [InlineData("AlreadyShared", "You already exchanged e-mails about this listing.")]
    [InlineData("NotContactable", "This listing is no longer accepting contact.")]
    [InlineData("Brand-new-state", "Contact requests are temporarily unavailable. Please try again in a moment.")]
    public void OtherStates_ShowOneFixedSentence_AndNoButton(string state, string expected)
    {
        Eligibility(state, again: new DateTimeOffset(2026, 10, 29, 14, 30, 0, TimeSpan.Zero));

        var cut = RenderPage(Listing());

        cut.Find("[data-contact-section] p[data-contact-state]").TextContent.ShouldBe(expected);
        cut.FindAll("a[data-contact-button]").ShouldBeEmpty();
        cut.FindAll("a[data-contact-signin]").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-1/S13")]
    [InlineData(true)]
    [InlineData(false)]
    public void ContactableFalse_HidesTheButtonForVisitorsAndSignedInPeople(bool signedIn)
    {
        Eligibility("Available");
        var listing = Listing();

        var cut = RenderPage(new ListingDetailsWire { Id = listing.Id, Title = listing.Title, Type = listing.Type, Species = listing.Species, Status = "Active", AreaText = listing.AreaText, OccurredOn = listing.OccurredOn, Viewer = listing.Viewer, Contactable = false }, signedIn);

        cut.Find("[data-contact-state=NotContactable]").TextContent.ShouldBe("This listing is no longer accepting contact.");
        cut.FindAll("a[data-contact-button], a[data-contact-signin]").ShouldBeEmpty();
        VerifyNoEligibilityCall();
    }

    [Fact]
    public void ContactableAbsent_KeepsTheVisitorButton()
    {
        RenderPage(Listing(), signedIn: false).Find("a[data-contact-signin]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S10")]
    public void OwnListingState_ShowsNoContactSection()
    {
        Eligibility("OwnListing");

        RenderPage(Listing()).FindAll("[data-contact-section]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S10")]
    public void Author_SeesNoContactSection_AndNothingAsksMain()
    {
        var cut = RenderPage(Listing(author: true));

        cut.FindAll("[data-contact-section]").ShouldBeEmpty();
        cut.Find("p.notice").TextContent.ShouldContain("This is your listing.");
        VerifyNoEligibilityCall();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S12")]
    public void Visitor_SeesTheButton_ThatLeadsToSignInAndBackToTheListing_WithoutACall()
    {
        var cut = RenderPage(Listing(), signedIn: false);

        var link = cut.Find("a[data-contact-signin]");
        link.TextContent.ShouldBe("Contact the finder");
        link.GetAttribute("href").ShouldBe("/login?returnUrl=" + Uri.EscapeDataString($"/listings/{_listingId:D}"));
        cut.Find("[data-contact-section] .hint").TextContent.ShouldBe("You will be asked to sign in first.");
        VerifyNoEligibilityCall();
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-1/S11")]
    [InlineData("Closed")]
    [InlineData("Removed")]
    public void SignedInStaffOnAListingThatIsNotActive_SeesNoLongerAcceptingContact_WithoutACall(string status)
    {
        var cut = RenderPage(Listing(status: status, staff: true));

        cut.Find("[data-contact-state=NotContactable]").TextContent.ShouldBe("This listing is no longer accepting contact.");
        VerifyNoEligibilityCall();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S13")]
    public void ImportedListing_NotContactable_ShowsTheNoLongerAcceptingSentence()
    {
        Eligibility("NotContactable");

        var cut = RenderPage(Listing());

        cut.Find("[data-contact-state=NotContactable]").ShouldNotBeNull();
        cut.FindAll("a[data-contact-button]").ShouldBeEmpty();
    }

    [Fact]
    public void SessionEnded401_KeepsThePublicPage_AndOffersTheSignIn()
    {
        _main.Setup(m => m.GetContactEligibilityAsync(_listingId, Any))
            .ReturnsAsync(MainResult<ContactEligibilityWire>.Failed(new MainFailure(401, null, MainFailure.NoFieldErrors, null, null, null)));

        var cut = RenderPage(Listing());

        cut.Find("a[data-contact-signin]").ShouldNotBeNull();
        cut.Find("h1").TextContent.ShouldBe("Found cat - Antakalnis");
        _http.Response.StatusCode.ShouldBe(200);
    }

    [Theory]
    [InlineData(503)]
    [InlineData(429)]
    [InlineData(500)]
    public void EligibilityOutage_ShowsANeutralSentence_AndTheListingStays(int status)
    {
        _main.Setup(m => m.GetContactEligibilityAsync(_listingId, Any))
            .ReturnsAsync(MainResult<ContactEligibilityWire>.Failed(new MainFailure(status, null, MainFailure.NoFieldErrors, null, null, null)));

        var cut = RenderPage(Listing());

        cut.Find("[data-contact-state=Unavailable]").TextContent.ShouldBe("Contact requests are temporarily unavailable. Please try again in a moment.");
        cut.Find("h1").TextContent.ShouldBe("Found cat - Antakalnis");
        _http.Response.StatusCode.ShouldBe(200);
    }

    [Fact]
    public void NoAnswerFromMain_ShowsTheNeutralSentence()
    {
        _main.Setup(m => m.GetContactEligibilityAsync(_listingId, Any))
            .ReturnsAsync(MainResult<ContactEligibilityWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout)));

        RenderPage(Listing()).Find("[data-contact-state=Unavailable]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S1")]
    public void ContactSection_HasNoAddress_NoPhone_AndNoMailto()
    {
        Eligibility("Available");

        var markup = RenderPage(Listing()).Find("[data-contact-section]").OuterHtml;

        markup.ShouldNotContain("mailto:", Case.Insensitive);
        markup.ShouldNotContain("tel:", Case.Insensitive);
        markup.ShouldNotContain("@", Case.Sensitive);
    }
}
