using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Contact;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Moq;
using ContactPage = AIAnimalFind.Web.Components.Pages.Listings.ContactAuthor;
using DetailsPage = AIAnimalFind.Web.Components.Pages.My.ContactRequestDetails;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>
/// The contact pages for a person whose address is not verified (FEAT-013 T14): the eligibility state, a direct 403 from Main, the accept button that is
/// explained instead of offered, decline and withdraw that stay, the notice of a refused accept and the mapper. Verified people see the old pages
/// (the FEAT-011 page tests run with a verified session).
/// </summary>
public sealed class ContactEmailVerificationWebTests : WebTestContext
{
    private static readonly Guid _listing = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _own = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");
    private static readonly Guid _request = Guid.Parse("11111111-aaaa-4aaa-8aaa-111111111111");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public ContactEmailVerificationWebTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.User = User("anna.k@example.com");
        _http.Request.ContentType = "application/x-www-form-urlencoded";
        _http.Request.Form = new FormCollection([]);
        _main.Setup(m => m.GetListingAsync(_listing, Any)).ReturnsAsync(MainResult<ListingDetailsWire>.Success(new ListingDetailsWire { Id = _listing, Title = "Found cat" }));
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private static ContactCardWire Card(Guid id) => new() { Id = id, Title = "My lost dog", Type = "Lost", Species = "Dog", AreaText = "Kaunas", OccurredOn = new DateOnly(2026, 10, 12), Available = true };

    private void Eligibility(string state) =>
        _main.Setup(m => m.GetContactEligibilityAsync(_listing, Any)).ReturnsAsync(MainResult<ContactEligibilityWire>.Success(
            new ContactEligibilityWire { State = state, EligibleListings = state == "Available" ? [Card(_own)] : [], DailyLimit = 10 }));

    private IRenderedComponent<ContactPage> RenderContact(bool post = false)
    {
        _http.Request.Method = post ? "POST" : "GET";
        _http.Request.Form = new FormCollection(new Dictionary<string, StringValues> { [ContactAuthorInput.AttachedField] = new[] { _own.ToString("D") } });
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listing:D}/contact");
        return Render<ContactPage>(p => p.Add(c => c.Id, _listing).AddCascadingValue(_http));
    }

    // ---- eligibility state --------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S2")]
    public void Contact_EmailNotVerifiedState_ShowsTheMessageAndTheLink_NoForm()
    {
        Eligibility("EmailNotVerified");

        var cut = RenderContact();

        cut.Find("[data-verify-email]").TextContent.ShouldBe("Verify your e-mail first");
        cut.Find("[data-verify-link]").GetAttribute("href").ShouldBe("/account/email-verification");
        cut.FindAll("form").ShouldBeEmpty();
        cut.FindAll("input[name=attached]").ShouldBeEmpty();
        _main.Verify(m => m.CreateContactRequestAsync(It.IsAny<CreateContactRequestWire>(), Any), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S2")]
    public void Contact_AnUnknownFutureState_StillFallsBackSafely()
    {
        Eligibility("SomethingNew");

        var cut = RenderContact();

        cut.Find("[data-unavailable]").TextContent.ShouldBe(ContactTexts.ContactUnavailable);
        cut.FindAll("form").ShouldBeEmpty();
        ContactStates.Parse("EmailNotVerified").ShouldBe(ContactState.EmailNotVerified);
        ContactStates.Parse("SomethingNew").ShouldBe(ContactState.Unknown);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S2")]
    public void Contact_DirectSubmit_Refused403_ShowsTheSameMessage_AndTheStatusIs403()
    {
        Eligibility("Available");
        _main.Setup(m => m.CreateContactRequestAsync(It.IsAny<CreateContactRequestWire>(), Any)).ReturnsAsync(MainResult<ContactRequestCreatedWire>.Failed(
            new MainFailure(403, "email-not-verified", MainFailure.NoFieldErrors, null, "00-abc", null)));
        var cut = RenderContact(post: true);
        typeof(ContactPage).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<ContactAuthorInput>().Consent = true;

        cut.Find("form[method=post]").Submit();

        cut.Find("[data-verify-email]").TextContent.ShouldBe("Verify your e-mail first");
        _http.Response.StatusCode.ShouldBe(403);
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string>(), It.IsAny<AuthenticationProperties>()), Times.Never);
        new Uri(Services.GetRequiredService<NavigationManager>().Uri).AbsolutePath.ShouldNotBe("/access-denied");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S2")]
    public void Listing_Block_ShowsTheMessageAndALinkForTheState()
    {
        Eligibility("EmailNotVerified");

        var cut = Render<ContactBlock>(p => p.Add(c => c.ListingId, _listing).Add(c => c.Status, "Active").Add(c => c.SignedIn, true).AddCascadingValue(_http));

        cut.Find("[data-contact-state=EmailNotVerified]").TextContent.ShouldBe("Verify your e-mail first");
        cut.Find("[data-verify-link]").GetAttribute("href").ShouldBe("/account/email-verification");
        cut.FindAll("[data-contact-button]").ShouldBeEmpty();
    }

    // ---- details page --------------------------------------------------------------------------------------------------------------

    private static ContactRequestDetailWire Author(string status = "Open") => new()
    {
        Id = _request,
        Status = status,
        CreatedAt = new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero),
        ExpiresAt = new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
        Target = Card(_listing),
        Attached = [Card(_own)],
    };

    private static ContactRequestDetailWire Requester() => new()
    {
        Id = _request,
        Status = "Open",
        CreatedAt = new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero),
        ExpiresAt = new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
        Target = Card(_listing),
    };

    private IRenderedComponent<DetailsPage> RenderDetails(ContactRequestDetailWire detail, string query = "")
    {
        _main.Setup(m => m.GetContactRequestAsync(_request, Any)).ReturnsAsync(MainResult<ContactRequestDetailWire>.Success(detail));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/my/contact-requests/{_request:D}{query}");
        return Render<DetailsPage>(p => p.Add(c => c.Id, _request).AddCascadingValue(_http));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S3")]
    public void Details_Unverified_Author_AcceptIsExplainedNotOffered_DeclineStays()
    {
        var cut = RenderDetails(Author());

        cut.FindAll("[data-accept]").ShouldBeEmpty();
        cut.Find("[data-accept-disabled]").GetAttribute("aria-disabled").ShouldBe("true");
        cut.Find("[data-verify-note]").TextContent.ShouldContain("Verify your e-mail first");
        cut.Find("[data-verify-note] a").GetAttribute("href").ShouldBe("/account/email-verification");
        cut.Find("[data-decline]").GetAttribute("href").ShouldBe($"/my/contact-requests/{_request:D}?confirm=decline#decision");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S3")]
    public void Details_Unverified_Author_TheAcceptConfirmStepIsNeverShown()
    {
        var cut = RenderDetails(Author(), "?confirm=accept");

        cut.FindAll("[data-confirm=accept]").ShouldBeEmpty();
        cut.FindAll("form").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S4")]
    public void Details_Unverified_CanStillDeclineAndWithdraw()
    {
        RenderDetails(Author(), "?confirm=decline#decision").Find("[data-confirm=decline] form").GetAttribute("action").ShouldBe($"/my/contact-requests/{_request:D}/decline");
        RenderDetails(Requester(), "?confirm=withdraw").Find("[data-confirm=withdraw] form").GetAttribute("action").ShouldBe($"/my/contact-requests/{_request:D}/withdraw");
        RenderDetails(Requester()).Find("[data-withdraw]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S5")]
    public void Details_Verified_Author_SeesTheOldPage()
    {
        _http.User = VerifiedUser("anna.k@example.com");

        var cut = RenderDetails(Author());

        cut.Find("[data-accept]").ShouldNotBeNull();
        cut.FindAll("[data-accept-disabled]").ShouldBeEmpty();
        cut.FindAll("[data-verify-note]").ShouldBeEmpty();
        RenderDetails(Author(), "?confirm=accept").Find("[data-confirm=accept]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S3")]
    public void Details_TheRefusedAcceptNotice_SaysVerifyFirst_AndTheRequestStaysOpen()
    {
        var cut = RenderDetails(Author(), "?notice=verify-email");

        cut.Find("[data-notice]").TextContent.ShouldBe("Verify your e-mail first");
        cut.Find("[data-status]").TextContent.ShouldNotBeNullOrWhiteSpace();
        cut.Find("[data-decline]").ShouldNotBeNull();
        RenderDetails(Author("Accepted"), "?notice=verify-email").FindAll("[data-notice]").ShouldBeEmpty("a crafted link cannot claim an outcome for a request that is not open");
    }

    // ---- the answer endpoint and the mapper ------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S3")]
    public async Task AcceptEndpoint_MainRefuses403EmailNotVerified_RedirectsWithTheVerifyNotice()
    {
        var antiforgery = new Mock<Microsoft.AspNetCore.Antiforgery.IAntiforgery>();
        var main = new Mock<IMainApiClient>();
        main.Setup(m => m.AcceptContactRequestAsync(_request, Any)).ReturnsAsync(MainResult<ContactAnswerWire>.Failed(
            new MainFailure(403, "email-not-verified", MainFailure.NoFieldErrors, null, null, null)));
        var context = new DefaultHttpContext { User = User("anna.k@example.com") };
        context.Response.Body = new MemoryStream();

        var result = await ContactAnswerEndpoints.HandleAsync(context, _request, ContactAnswerAction.Accept, antiforgery.Object, main.Object, Mock.Of<IContactBadge>());
        await result.ExecuteAsync(context);

        context.Response.StatusCode.ShouldBe(303);
        context.Response.Headers.Location.ToString().ShouldBe($"/my/contact-requests/{_request:D}?notice=verify-email");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S2")]
    public void Mapper_403EmailNotVerified_IsOneFixedSentence_NotAnAccessDeniedPage()
    {
        var failure = new MainFailure(403, "email-not-verified", MainFailure.NoFieldErrors, null, null, null);

        failure.IsForbidden.ShouldBeFalse("a coded 403 is a named refusal, not a missing permission");
        MainProblemMapper.MapContactCreate(failure).Summary.ShouldBe(["Verify your e-mail first"]);
        MainProblemMapper.MapContactAnswer(failure).ShouldBe("Verify your e-mail first");
        MainProblemMapper.ContactAnswerNotice(failure).ShouldBe("verify-email");
        ContactTexts.NoticeText("verify-email").ShouldBe("Verify your e-mail first");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S2")]
    public void Texts_AreEnglishAndExact()
    {
        ContactTexts.NoticeVerifyEmail.ShouldBe("Verify your e-mail first");
        ContactTexts.VerifyEmailLinkText.ShouldBe("Verify your e-mail");
    }
}
