using System.Reflection;
using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Moq;
using ContactPage = AIAnimalFind.Web.Components.Pages.Listings.ContactAuthor;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The contact form (T31): the states, the 1 to 3 own listings, the consent, every refusal, the success and the way back to sign-in.</summary>
public sealed class ContactAuthorPageTests : WebTestContext
{
    private static readonly Guid _listing = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _m1 = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");
    private static readonly Guid _m2 = Guid.Parse("0b6e8f31-91c2-4a7d-b5e0-6d3c2f1a4e58");
    private static readonly Guid _m3 = Guid.Parse("c1d2e3f4-0a1b-4c2d-8e3f-4a5b6c7d8e9f");
    private static readonly Guid _m4 = Guid.Parse("d1d2e3f4-0a1b-4c2d-8e3f-4a5b6c7d8e9f");
    private static readonly Guid _request = Guid.Parse("77777777-7a0b-4c53-9f38-5f6c7a1d2b10");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public ContactAuthorPageTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.User = User("anna.k@example.com");
        _http.Request.ContentType = "application/x-www-form-urlencoded";
        _http.Request.Form = new FormCollection([]);

        Eligibility("Available", Card(_m1, "Lost cat Rex"), Card(_m2, "Found dog"), Card(_m3, "Found bird"), Card(_m4, "Lost hamster"));
        _main.Setup(m => m.GetListingAsync(_listing, Any)).ReturnsAsync(MainResult<ListingDetailsWire>.Success(new ListingDetailsWire { Id = _listing, Title = "Found cat - Antakalnis", Type = "Lost" }));
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    private static ContactCardWire Card(Guid id, string title) => new()
    {
        Id = id,
        Title = title,
        Type = "Lost",
        Species = "Cat",
        AreaText = "Vilnius",
        OccurredOn = new DateOnly(2026, 10, 14),
        ThumbnailPhotoId = Guid.Parse("11111111-1111-4111-8111-111111111111"),
        Available = true,
    };

    private void Eligibility(string state, params ContactCardWire[] cards) =>
        _main.Setup(m => m.GetContactEligibilityAsync(_listing, Any)).ReturnsAsync(MainResult<ContactEligibilityWire>.Success(
            new ContactEligibilityWire { State = state, EligibleListings = [.. cards], OpenRequestSentAt = new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero), AvailableAgainAt = new DateTimeOffset(2026, 10, 29, 14, 30, 0, TimeSpan.Zero), DailyLimit = 10 }));

    private void EligibilityFails(MainFailure failure) =>
        _main.Setup(m => m.GetContactEligibilityAsync(_listing, Any)).ReturnsAsync(MainResult<ContactEligibilityWire>.Failed(failure));

    private void CreateReturns(MainResult<ContactRequestCreatedWire> result) =>
        _main.Setup(m => m.CreateContactRequestAsync(It.IsAny<CreateContactRequestWire>(), Any)).ReturnsAsync(result);

    private static MainResult<ContactRequestCreatedWire> Created() =>
        MainResult<ContactRequestCreatedWire>.Success(new ContactRequestCreatedWire { Id = _request, Status = "Open", CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddDays(7) });

    private static MainResult<ContactRequestCreatedWire> Fails(int status, string? code = null, TimeSpan? retryAfter = null, DateTimeOffset? again = null, Dictionary<string, string[]>? fields = null) =>
        MainResult<ContactRequestCreatedWire>.Failed(new MainFailure(status, code, fields ?? MainFailure.NoFieldErrors, retryAfter, "00-abc", null, again));

    private IRenderedComponent<ContactPage> RenderPage(bool post = false, params Guid[] posted)
    {
        _http.Request.Method = post ? "POST" : "GET";
        _http.Request.Form = new FormCollection(new Dictionary<string, StringValues> { [ContactAuthorInput.AttachedField] = posted.Select(id => id.ToString("D")).ToArray() });
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listing:D}/contact");
        return Render<ContactPage>(p => p.Add(c => c.Id, _listing).AddCascadingValue(_http));
    }

    private static ContactAuthorInput FormModel(IRenderedComponent<ContactPage> cut) =>
        typeof(ContactPage).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<ContactAuthorInput>();

    private static async Task SubmitAsync(IRenderedComponent<ContactPage> cut, bool consent)
    {
        FormModel(cut).Consent = consent;
        await cut.Find("form[method=post]").SubmitAsync();
    }

    private void VerifyNoCreate() => _main.Verify(m => m.CreateContactRequestAsync(It.IsAny<CreateContactRequestWire>(), Any), Times.Never);

    // ---- the states ----

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S2")]
    public void Get_Available_ShowsEachOwnListingAsACheckboxCard_WithAnAccessibleLabel()
    {
        var cut = RenderPage();

        cut.Find("h1").TextContent.ShouldBe("Contact the owner");
        cut.Find("[data-target]").TextContent.ShouldContain("Found cat - Antakalnis");
        var boxes = cut.FindAll("input[name=attached]");
        boxes.Count.ShouldBe(4);
        foreach (var box in boxes)
        {
            box.GetAttribute("type").ShouldBe("checkbox");
            box.HasAttribute("checked").ShouldBeFalse();
            cut.Find($"label[for={box.Id}]").TextContent.ShouldContain("Vilnius");
        }

        cut.Find($"label[for=attach-{_m1:N}]").TextContent.ShouldContain("Lost cat Rex");
        cut.Find("fieldset legend").TextContent.ShouldContain("choose 1 to 3");
        cut.Find("fieldset").GetAttribute("data-max-select").ShouldBe("3");
        cut.Find("img").GetAttribute("src").ShouldBe($"/listing-photos/{_m1:D}/11111111-1111-4111-8111-111111111111/thumb");
        cut.Find("img").GetAttribute("alt").ShouldBe(string.Empty);
        VerifyNoCreate();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S7")]
    public void Get_Available_HasTheExactConsentText_ThePrivacyNote_AndNoFreeText()
    {
        var cut = RenderPage();

        cut.Find("label[for=consent]").TextContent.ShouldBe("I agree to share my e-mail address if the owner accepts");
        var consent = cut.Find("input#consent");
        consent.GetAttribute("type").ShouldBe("checkbox");
        consent.GetAttribute("name").ShouldBe("Input.Consent");
        consent.HasAttribute("checked").ShouldBeFalse();
        cut.Find("[data-privacy-note]").TextContent.ShouldContain("which of your public listings you attached");
        cut.Find("[data-privacy-note]").TextContent.ShouldContain("no exact location, no e-mail, no phone");
        cut.FindAll("textarea").ShouldBeEmpty();
        cut.FindAll("input[type=text]").ShouldBeEmpty();
        cut.FindAll("input[type=email]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Security")]
    public void Get_TheForm_IsAPostWithAntiforgery_SubmitOnce_AndTheAgreedName()
    {
        var cut = RenderPage();

        var form = cut.Find("form");
        form.GetAttribute("method").ShouldBe("post");
        form.HasAttribute("data-submit-once").ShouldBeTrue();
        var razor = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Pages", "Listings", "ContactAuthor.razor"));
        razor.ShouldContain("FormName=\"contact-author\"");
        razor.ShouldNotContain("IgnoreAntiforgery");
        razor.ShouldNotContain("DisableAntiforgery");
        cut.Find("a[data-cancel]").GetAttribute("href").ShouldBe($"/listings/{_listing:D}");
        cut.Find("button[type=submit]").TextContent.ShouldBe("Send request");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S5")]
    public void Get_NoEligibleListing_ShowsTheStoryTextAndALinkToCreateOne_NoForm()
    {
        Eligibility("NoEligibleListing");

        var cut = RenderPage();

        cut.Find("[data-no-eligible]").TextContent.ShouldBe("To contact the owner, first publish your own listing.");
        var link = cut.Find("a[data-create-listing]");
        link.TextContent.ShouldBe("Create a listing");
        link.GetAttribute("href").ShouldBe("/listings/new");
        cut.FindAll("form").ShouldBeEmpty();
        cut.FindAll("input").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S5")]
    public void Get_AvailableButNothingToAttach_IsTheNoEligibleListingState()
    {
        Eligibility("Available");

        var cut = RenderPage();

        cut.Find("[data-no-eligible]").ShouldNotBeNull();
        cut.FindAll("form").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S8")]
    public void Get_RequestOpen_ShowsTheDateAndNoForm()
    {
        Eligibility("RequestOpen");

        var cut = RenderPage();

        cut.Find("[data-request-open]").TextContent.ShouldBe("Request sent on 28 October 2026.");
        cut.Find("a[href='/my/contact-requests?box=sent']").ShouldNotBeNull();
        cut.FindAll("form").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-1/S8")]
    [Trait("AC", "FEAT-011/US-1/S9")]
    [Trait("AC", "FEAT-011/US-1/S10")]
    [Trait("AC", "FEAT-011/US-1/S11")]
    [InlineData("NotContactable", "This listing is no longer accepting contact.")]
    [InlineData("OwnListing", "This is your own listing.")]
    [InlineData("CoolDown", "You can send a new request for this listing after 29 October 2026, 14:30 UTC.")]
    [InlineData("AlreadyShared", "You already exchanged e-mails about this listing.")]
    [InlineData("DailyLimit", "Daily limit reached (10). Try again after 29 October 2026, 14:30 UTC.")]
    [InlineData("SomethingNew", "Contact requests are temporarily unavailable. Please try again in a moment.")]
    public void Get_OtherStates_ShowOneFixedSentenceAndNoForm(string state, string expected)
    {
        Eligibility(state);

        var cut = RenderPage();

        cut.Find("p.notice").TextContent.ShouldBe(expected);
        cut.FindAll("form").ShouldBeEmpty();
        cut.Find($"a[href='/listings/{_listing:D}']").TextContent.ShouldBe("Back to the listing");
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-1/S8")]
    [InlineData("RequestOpen")]
    [InlineData("NotContactable")]
    [InlineData("NoEligibleListing")]
    [InlineData("DailyLimit")]
    public async Task Post_WhenTheFormCannotBeShownAnyMore_SendsNothing_AndStillAnswers(string state)
    {
        Eligibility(state);
        var cut = RenderPage(post: true, _m1);

        await cut.Find("form[method=post]").SubmitAsync();

        VerifyNoCreate();
        cut.FindAll("form").ShouldBeEmpty();
        cut.Find("p.notice").ShouldNotBeNull();
        _http.Response.StatusCode.ShouldBe(409);
    }

    [Fact]
    public void Get_WhenTheFormCannotBeShown_HasNoHiddenFormEither()
    {
        Eligibility("RequestOpen");

        RenderPage().FindAll("form").ShouldBeEmpty();
    }

    // ---- refusing the form before Main ----

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S3")]
    public async Task Post_NothingChosen_ShowsTheStoryMessage_WithoutACall()
    {
        var cut = RenderPage(post: true);

        await SubmitAsync(cut, consent: true);

        cut.Find("#attach-error").TextContent.ShouldContain("Choose at least one of your listings so the owner knows who is asking.");
        cut.Find("#contact-errors").TextContent.ShouldContain("Choose at least one of your listings");
        VerifyNoCreate();
        _http.Response.StatusCode.ShouldBe(400);
        Uri.ShouldEndWith("/contact");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S4")]
    public async Task Post_FourChosen_ShowsTheLimitMessage_WithoutACall()
    {
        var cut = RenderPage(post: true, _m1, _m2, _m3, _m4);

        await SubmitAsync(cut, consent: true);

        cut.Find("#attach-error").TextContent.ShouldContain("You can attach up to 3 listings.");
        VerifyNoCreate();
        cut.FindAll("input[name=attached][checked]").Count.ShouldBe(4);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S7")]
    public async Task Post_ConsentMissing_ShowsTheStoryMessage_KeepsTheChoice_WithoutACall()
    {
        var cut = RenderPage(post: true, _m1, _m2);

        await SubmitAsync(cut, consent: false);

        cut.Find("#consent-error").TextContent.ShouldContain("Please agree to share your e-mail if the owner accepts.");
        cut.Find("#consent").GetAttribute("aria-invalid").ShouldBe("true");
        cut.Find("#consent").GetAttribute("aria-describedby").ShouldBe("consent-hint consent-error");
        cut.FindAll("input[name=attached][checked]").Select(b => b.GetAttribute("value")).ShouldBe([_m1.ToString("D"), _m2.ToString("D")]);
        VerifyNoCreate();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S3")]
    [Trait("AC", "FEAT-011/US-1/S7")]
    public async Task Post_NothingChosenAndNoConsent_ShowsBothMessages_AndTheSummaryTakesTheFocus()
    {
        var cut = RenderPage(post: true);

        await SubmitAsync(cut, consent: false);

        cut.Find("#attach-error").ShouldNotBeNull();
        cut.Find("#consent-error").ShouldNotBeNull();
        cut.FindAll("#contact-errors p").Count.ShouldBe(2);
        var focus = cut.Find("[data-focus-on-load]");
        focus.GetAttribute("tabindex").ShouldBe("-1");
        focus.QuerySelector("#contact-errors").ShouldNotBeNull();
    }

    [Fact]
    public void Get_NoErrors_HasNoFocusTarget()
    {
        RenderPage().FindAll("[data-focus-on-load]").ShouldBeEmpty();
    }

    [Fact]
    public async Task Post_AValueThatIsNotAnId_IsIgnored()
    {
        _http.Request.Method = "POST";
        _http.Request.Form = new FormCollection(new Dictionary<string, StringValues> { [ContactAuthorInput.AttachedField] = new[] { "not-an-id", _m1.ToString("D") } });
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listing:D}/contact");
        CreateReturns(Created());
        var cut = Render<ContactPage>(p => p.Add(c => c.Id, _listing).AddCascadingValue(_http));

        await SubmitAsync(cut, consent: true);

        _main.Verify(m => m.CreateContactRequestAsync(It.Is<CreateContactRequestWire>(r => r.AttachedListingIds.SequenceEqual(new[] { _m1 })), Any), Times.Once);
    }

    // ---- sending ----

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S1")]
    public async Task Post_Valid_SendsTheContractRequest_AndGoesToTheRequestWithTheSentNotice()
    {
        CreateReturns(Created());
        var cut = RenderPage(post: true, _m2, _m1);

        await SubmitAsync(cut, consent: true);

        _main.Verify(m => m.CreateContactRequestAsync(
            It.Is<CreateContactRequestWire>(r => r.ListingId == _listing && r.Consent && r.ConsentVersion == 1 && r.AttachedListingIds.SequenceEqual(new[] { _m2, _m1 })),
            Any), Times.Once);
        Uri.ShouldEndWith($"/my/contact-requests/{_request:D}?notice=sent");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S3")]
    public async Task Post_OneChosen_IsTheLowerBound_AndIsSent()
    {
        CreateReturns(Created());
        var cut = RenderPage(post: true, _m1);

        await SubmitAsync(cut, consent: true);

        _main.Verify(m => m.CreateContactRequestAsync(It.Is<CreateContactRequestWire>(r => r.AttachedListingIds.SequenceEqual(new[] { _m1 })), Any), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S4")]
    public async Task Post_ThreeChosen_IsTheUpperBound_AndIsSent()
    {
        CreateReturns(Created());
        var cut = RenderPage(post: true, _m1, _m2, _m3);

        await SubmitAsync(cut, consent: true);

        _main.Verify(m => m.CreateContactRequestAsync(It.Is<CreateContactRequestWire>(r => r.AttachedListingIds.Count == 3), Any), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S6")]
    public async Task Post_ADuplicateOrForeignId_IsForwardedUnchanged_SoMainDecides_AndTheRefusalIsShown()
    {
        var foreign = Guid.Parse("99999999-9999-4999-8999-999999999999");
        CreateReturns(Fails(409, "attachment-not-eligible"));
        var cut = RenderPage(post: true, _m1, _m1, foreign);

        await SubmitAsync(cut, consent: true);

        _main.Verify(m => m.CreateContactRequestAsync(It.Is<CreateContactRequestWire>(r => r.AttachedListingIds.SequenceEqual(new[] { _m1, _m1, foreign })), Any), Times.Once);
        cut.Markup.ShouldContain("cannot be attached any more");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S1")]
    public void SentNotice_IsTheStorySentence()
    {
        ContactTexts.NoticeText("sent", "Lost").ShouldBe("Request sent. The owner has 7 days to answer.");
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-1/S6")]
    [Trait("AC", "FEAT-011/US-1/S8")]
    [Trait("AC", "FEAT-011/US-1/S9")]
    [Trait("AC", "FEAT-011/US-1/S10")]
    [Trait("AC", "FEAT-011/US-1/S11")]
    [InlineData(409, "listing-not-contactable", "This listing is no longer accepting contact.", 409)]
    [InlineData(409, "own-listing", "This is your own listing.", 409)]
    [InlineData(409, "attachment-not-eligible", "One of the listings you chose cannot be attached any more.", 409)]
    [InlineData(409, "contact-request-open", "You already sent a request for this listing.", 409)]
    [InlineData(409, "contact-cooldown", "You can send a new request for this listing after 29 October 2026, 14:30 UTC.", 409)]
    [InlineData(409, "contact-already-shared", "You already exchanged e-mails about this listing.", 409)]
    [InlineData(409, "try-again", "Your previous request is still being processed.", 409)]
    [InlineData(429, "contact-daily-limit", "Daily limit reached (10). Try again after 29 October 2026, 14:30 UTC.", 429)]
    [InlineData(503, "database-unavailable", "Contact requests are temporarily unavailable.", 503)]
    [InlineData(500, null, "Something went wrong. Please reload the page and try again.", 503)]
    public async Task Post_EveryRefusal_ShowsOneFixedSentence_AndTheMatchingStatus(int status, string? code, string expected, int pageStatus)
    {
        CreateReturns(Fails(status, code, again: new DateTimeOffset(2026, 10, 29, 14, 30, 0, TimeSpan.Zero)));
        var cut = RenderPage(post: true, _m1);

        await SubmitAsync(cut, consent: true);

        cut.Find("#contact-errors").TextContent.ShouldContain(expected);
        cut.Markup.ShouldNotContain("Server text");
        _http.Response.StatusCode.ShouldBe(pageStatus);
        Uri.ShouldEndWith("/contact");
        cut.FindAll("input[name=attached][checked]").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S9")]
    public async Task Post_DailyLimit_UsesTheNumberOfTheEligibilityAnswer()
    {
        _main.Setup(m => m.GetContactEligibilityAsync(_listing, Any)).ReturnsAsync(MainResult<ContactEligibilityWire>.Success(
            new ContactEligibilityWire { State = "Available", EligibleListings = [Card(_m1, "Mine")], DailyLimit = 5 }));
        CreateReturns(Fails(429, "contact-daily-limit", TimeSpan.FromMinutes(40), new DateTimeOffset(2026, 10, 29, 14, 30, 0, TimeSpan.Zero)));
        var cut = RenderPage(post: true, _m1);

        await SubmitAsync(cut, consent: true);

        cut.Markup.ShouldContain("Daily limit reached (5). Try again after 29 October 2026, 14:30 UTC.");
        _http.Response.StatusCode.ShouldBe(429);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S7")]
    public async Task Post_WithoutAnEmailInTheSession_SendsNothing_AndSaysWhy()
    {
        _http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10")], SessionCookie.Scheme));
        var cut = RenderPage(post: true, _m1);

        await SubmitAsync(cut, consent: true);

        VerifyNoCreate();
        cut.Markup.ShouldContain("We could not find the e-mail address of your account, so the request was not sent.");
        _http.Response.StatusCode.ShouldBe(409);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S9")]
    public async Task Post_DailyLimit_DisablesTheButtonUntilTheWaitIsOver()
    {
        CreateReturns(Fails(429, "contact-daily-limit", TimeSpan.FromMinutes(40)));
        var cut = RenderPage(post: true, _m1);

        await SubmitAsync(cut, consent: true);

        var button = cut.Find("button[type=submit]");
        button.HasAttribute("disabled").ShouldBeTrue();
        button.GetAttribute("data-retry-after").ShouldBe("2400");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S3")]
    public async Task Post_MainRefusesTheAttachments_ShowsTheFieldMessage()
    {
        CreateReturns(Fails(400, fields: new Dictionary<string, string[]> { ["attachments"] = ["attachments.too-many"] }));
        var cut = RenderPage(post: true, _m1);

        await SubmitAsync(cut, consent: true);

        cut.Find("#attach-error").TextContent.ShouldContain("You can attach up to 3 listings.");
        _http.Response.StatusCode.ShouldBe(400);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S12")]
    public async Task Post_SessionEnded401_SignsOutAndGoesToSignInWithTheWayBack()
    {
        CreateReturns(Fails(401, "account-deleted"));
        var cut = RenderPage(post: true, _m1);

        await SubmitAsync(cut, consent: true);

        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), SessionCookie.Scheme, It.IsAny<AuthenticationProperties>()), Times.Once);
        Uri.ShouldContain("/login?returnUrl=");
        Uri.ShouldContain(Uri_Escape($"/listings/{_listing:D}/contact"));
        Uri.ShouldContain("reason=session-ended");
    }

    private static string Uri_Escape(string value) => System.Uri.EscapeDataString(value);

    // ---- reading the eligibility fails ----

    [Fact]
    public void Get_Eligibility401_GoesToSignInWithTheFormAsTheWayBack()
    {
        EligibilityFails(new MainFailure(401, null, MainFailure.NoFieldErrors, null, null, null));

        RenderPage();

        Uri.ShouldContain("/login?returnUrl=" + Uri_Escape($"/listings/{_listing:D}/contact"));
    }

    [Fact]
    public void Get_Eligibility403_GoesToAccessDenied()
    {
        EligibilityFails(new MainFailure(403, null, MainFailure.NoFieldErrors, null, null, null));

        RenderPage();

        Uri.ShouldEndWith("/access-denied");
    }

    [Theory]
    [InlineData(503, "Contact requests are temporarily unavailable. Please try again in a moment.", 503)]
    [InlineData(429, "Too many requests. Please wait a moment and try again.", 429)]
    public void Get_EligibilityOutageOrThrottle_ShowsAFixedSentenceAndNoForm(int status, string expected, int pageStatus)
    {
        EligibilityFails(new MainFailure(status, null, MainFailure.NoFieldErrors, null, null, null));

        var cut = RenderPage();

        cut.Find("p.notice").TextContent.ShouldBe(expected);
        cut.FindAll("form").ShouldBeEmpty();
        _http.Response.StatusCode.ShouldBe(pageStatus);
    }

    [Fact]
    public void Get_NoAnswerFromMain_ShowsTheOutageSentence()
    {
        EligibilityFails(MainFailure.Unavailable(MainUnavailableReason.Timeout));

        var cut = RenderPage();

        cut.Find("p.notice").TextContent.ShouldBe("Contact requests are temporarily unavailable. Please try again in a moment.");
        _http.Response.StatusCode.ShouldBe(503);
    }

    [Fact]
    public void Get_AnUnavailableCardInTheEligibleList_IsNotOffered()
    {
        Eligibility("Available", Card(_m1, "Mine"), new ContactCardWire { Id = _m2, Available = false });

        RenderPage().FindAll("input[name=attached]").Count.ShouldBe(1);
    }

    [Fact]
    public async Task Post_WhenTheEligibilityReadFailed_KeepsThe503()
    {
        EligibilityFails(new MainFailure(503, null, MainFailure.NoFieldErrors, null, null, null));
        var cut = RenderPage(post: true, _m1);

        await cut.Find("form[method=post]").SubmitAsync();

        _http.Response.StatusCode.ShouldBe(503);
    }

    [Fact]
    public void Get_TheListingTitleCannotBeRead_StillShowsTheForm()
    {
        _main.Setup(m => m.GetListingAsync(_listing, Any)).ReturnsAsync(MainResult<ListingDetailsWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout)));

        var cut = RenderPage();

        cut.FindAll("[data-target]").ShouldBeEmpty();
        cut.Find("form").ShouldNotBeNull();
    }

    [Theory]
    [InlineData("Available", true)]
    [InlineData("RequestOpen", false)]
    [InlineData("CoolDown", false)]
    public void Get_TheListingReadFails_KeepsTheStateAndTheNeutralHeading(string state, bool showsForm)
    {
        Eligibility(state, Card(_m1, "Lost cat Rex"));
        _main.Setup(m => m.GetListingAsync(_listing, Any)).ReturnsAsync(MainResult<ListingDetailsWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout)));

        var cut = RenderPage();

        cut.Find("h1").TextContent.ShouldBe(ContactTexts.FormHeading(null));
        cut.Find("h1").TextContent.ShouldBe("Contact request");
        (cut.FindAll("form").Count == 1).ShouldBe(showsForm);
        _http.Response.StatusCode.ShouldBe(200);
    }

    // ---- the page itself ----

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S12")]
    public void Page_IsProtected_NotAnonymous_AndHasTheAgreedRoute()
    {
        typeof(ContactPage).GetCustomAttributes<AuthorizeAttribute>().ShouldHaveSingleItem();
        typeof(ContactPage).GetCustomAttributes<AllowAnonymousAttribute>().ShouldBeEmpty();
        typeof(ContactPage).GetCustomAttributes<RouteAttribute>().Select(r => r.Template).ShouldBe(["/listings/{id:guid}/contact"]);
    }

    [Fact]
    public void Markup_HoldsNoEmailAddress_AndNoUserTextOutsideEncodedTitles()
    {
        Eligibility("Available", Card(_m1, "<img src=x onerror=alert(1)>"));

        var cut = RenderPage();

        cut.FindAll("img[onerror]").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("anna.k@example.com");
    }
}
