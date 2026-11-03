using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Contact;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using ContactPage = AIAnimalFind.Web.Components.Pages.Listings.ContactAuthor;
using DetailsPage = AIAnimalFind.Web.Components.Pages.My.ContactRequestDetails;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014 slice 5: the contact pages word the other person by the type of the listing (owner, finder, other person), never "author".</summary>
public sealed class ContactWordingTests : WebTestContext
{
    private static readonly Guid _listing = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _mine = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");
    private static readonly Guid _request = Guid.Parse("11111111-aaaa-4aaa-8aaa-111111111111");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public ContactWordingTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.User = VerifiedUser();
        _http.Request.Method = "GET";
        _http.Request.ContentType = "application/x-www-form-urlencoded";
        _http.Request.Form = new FormCollection([]);
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private static ContactCardWire Card(Guid id, string type) =>
        new() { Id = id, Title = "My listing", Type = type, Species = "Dog", AreaText = "Kaunas", OccurredOn = new DateOnly(2026, 10, 12), Available = true };

    private void Eligible(string state = "Available") =>
        _main.Setup(m => m.GetContactEligibilityAsync(_listing, Any)).ReturnsAsync(MainResult<ContactEligibilityWire>.Success(
            new ContactEligibilityWire { State = state, EligibleListings = [Card(_mine, "Lost")] }));

    private void ListingType(string? type) =>
        _main.Setup(m => m.GetListingAsync(_listing, Any)).ReturnsAsync(MainResult<ListingDetailsWire>.Success(
            new ListingDetailsWire { Id = _listing, Title = "A listing", Type = type, SightingOnly = true }));

    private IRenderedComponent<ContactPage> RenderForm()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listing:D}/contact");
        return Render<ContactPage>(p => p.Add(c => c.Id, _listing).AddCascadingValue(_http));
    }

    [Theory]
    [Trait("AC", "FEAT-014/S5")]
    [InlineData("Lost", "owner")]
    [InlineData("Found", "finder")]
    [InlineData(null, "other person")]
    [InlineData("Other", "other person")]
    public void Role_IsOwnerForLost_FinderForFound_AndNeutralOtherwise(string? type, string expected)
    {
        ContactTexts.Role(type).ShouldBe(expected);
    }

    [Theory]
    [Trait("AC", "FEAT-014/S5")]
    [InlineData("Lost", "Contact the owner", "Contact the owner", "if the owner accepts.", "To contact the owner, first")]
    [InlineData("Found", "Contact the finder", "Contact the finder", "if the finder accepts.", "To contact the finder, first")]
    [InlineData(null, "Send a contact request", "Contact request", "if the other person accepts.", "To send a request, first")]
    public void EveryTypeDependentText_IsWordedForTheType(string? type, string button, string heading, string share, string noEligible)
    {
        ContactTexts.ContactTheAuthor(type).ShouldBe(button);
        ContactTexts.FormHeading(type).ShouldBe(heading);
        ContactTexts.ShareHint(type).ShouldEndWith(share);
        ContactTexts.NoEligibleListing(type).ShouldStartWith(noEligible);

        var role = ContactTexts.Role(type);
        ContactTexts.AttachLegend(type).ShouldBe($"Your listings to show the {role} (choose 1 to 3)");
        ContactTexts.ConsentLabel(type).ShouldBe($"I agree to share my e-mail address if the {role} accepts");
        ContactTexts.RequestSent(type).ShouldBe($"Request sent. The {role} has 7 days to answer.");
        ContactTexts.ChooseAtLeastOne(type).ShouldBe($"Choose at least one of your listings so the {role} knows who is asking.");
        ContactTexts.ConsentRequired(type).ShouldBe($"Please agree to share your e-mail if the {role} accepts.");
        ContactTexts.RequesterWaiting(type).ShouldBe($"The {role} has not answered yet. Your e-mail address is shared only if they accept.");
        ContactTexts.ConfirmWithdrawText(type).ShouldBe($"Nothing is shared. The {role} is not told. You can send a new request for this listing after 24 hours.");
        ContactTexts.NoticeText("sent", type).ShouldBe(ContactTexts.RequestSent(type));
        ContactTexts.AttachHint(type).ShouldStartWith($"The {role} sees which");
        ContactTexts.PrivacyNote(type).ShouldContain($"before the {role} accepts.");
        ContactTexts.ConsentExplain(type).ShouldContain($"the {role}'s address");

        foreach (var text in new[]
        {
            button, heading, ContactTexts.ShareHint(type), ContactTexts.NoEligibleListing(type), ContactTexts.AttachLegend(type), ContactTexts.AttachHint(type),
            ContactTexts.PrivacyNote(type), ContactTexts.ConsentLabel(type), ContactTexts.ConsentExplain(type), ContactTexts.RequestSent(type),
            ContactTexts.ChooseAtLeastOne(type), ContactTexts.ConsentRequired(type), ContactTexts.RequesterWaiting(type), ContactTexts.ConfirmWithdrawText(type),
        })
        {
            text.ShouldNotContain("author", Case.Insensitive);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-014/S5")]
    public void ConsentVersion_StaysOne_BecauseTheMeaningDidNotChange()
    {
        ContactTexts.ConsentVersion.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S5")]
    public void ContactBlock_OnAFoundSightingOnlyListing_SaysFinder()
    {
        var cut = Render<ContactBlock>(p => p
            .Add(b => b.ListingId, _listing).Add(b => b.ListingType, "Found").Add(b => b.Status, "Active").Add(b => b.SignedIn, false));

        cut.Find("a[data-contact-signin]").TextContent.ShouldBe("Contact the finder");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S5")]
    public void ContactBlock_WithoutAKnownType_IsNeutral()
    {
        var cut = Render<ContactBlock>(p => p.Add(b => b.ListingId, _listing).Add(b => b.Status, "Active").Add(b => b.SignedIn, false));

        cut.Find("a[data-contact-signin]").TextContent.ShouldBe("Send a contact request");
    }

    [Theory]
    [Trait("AC", "FEAT-014/S5")]
    [InlineData("Lost", "owner")]
    [InlineData("Found", "finder")]
    public void Form_IsWordedByTheListingType_AndNoWordAuthorIsShown(string type, string role)
    {
        Eligible();
        ListingType(type);

        var cut = RenderForm();

        cut.Find("h1").TextContent.ShouldBe($"Contact the {role}");
        cut.Find("label[for=consent]").TextContent.ShouldBe($"I agree to share my e-mail address if the {role} accepts");
        cut.Find("legend").TextContent.ShouldBe($"Your listings to show the {role} (choose 1 to 3)");
        cut.Find("[data-privacy-note]").TextContent.ShouldContain($"The {role} will see");
        cut.Markup.ShouldNotContain("author", Case.Insensitive, "the form name is not shown, so the markup holds the word only if a text does");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S5")]
    public void Form_ForASightingOnlyFoundListing_SaysFinder()
    {
        Eligible();
        _main.Setup(m => m.GetListingAsync(_listing, Any)).ReturnsAsync(MainResult<ListingDetailsWire>.Success(
            new ListingDetailsWire { Id = _listing, Title = "Seen on the road", Type = "Found", SightingOnly = true }));

        RenderForm().Find("h1").TextContent.ShouldBe("Contact the finder");
    }

    [Theory]
    [Trait("AC", "FEAT-014/S5")]
    [InlineData("NoEligibleListing", "Found", "To contact the finder, first publish your own listing.")]
    [InlineData("NotContactable", "Lost", null)]
    public void Form_StatesWithoutAForm_StillReadTheListingForTheWording(string state, string type, string? expectedNotice)
    {
        Eligible(state);
        ListingType(type);

        var cut = RenderForm();

        cut.Find("h1").TextContent.ShouldBe($"Contact the {(type == "Found" ? "finder" : "owner")}");
        if (expectedNotice is not null)
        {
            cut.Find("[data-no-eligible]").TextContent.ShouldBe(expectedNotice);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-014/S5")]
    public void Form_WhenTheListingCannotBeRead_UsesTheNeutralWording_AndChangesNothingElse()
    {
        Eligible();
        _main.Setup(m => m.GetListingAsync(_listing, Any)).ReturnsAsync(MainResult<ListingDetailsWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout)));

        var cut = RenderForm();

        cut.Find("h1").TextContent.ShouldBe("Contact request");
        cut.Find("label[for=consent]").TextContent.ShouldBe("I agree to share my e-mail address if the other person accepts");
        cut.FindAll("[data-target]").ShouldBeEmpty();
        cut.Find("#attachments").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S5")]
    public void Form_WhenEligibilityCannotBeRead_TheHeadingIsNeutral_AndTheListingIsNotAsked()
    {
        _main.Setup(m => m.GetContactEligibilityAsync(_listing, Any)).ReturnsAsync(MainResult<ContactEligibilityWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout)));

        var cut = RenderForm();

        cut.Find("h1").TextContent.ShouldBe("Contact request");
        _main.Verify(m => m.GetListingAsync(It.IsAny<Guid>(), Any), Times.Never);
    }

    [Theory]
    [Trait("AC", "FEAT-014/S5")]
    [InlineData("Lost", "owner")]
    [InlineData("Found", "finder")]
    public void RequestDetails_RequesterView_IsWordedByTheTargetType(string type, string role)
    {
        var detail = new ContactRequestDetailWire
        {
            Id = _request,
            Status = "Open",
            CreatedAt = new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero),
            ExpiresAt = new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
            Target = Card(_listing, type),
        };
        _main.Setup(m => m.GetContactRequestAsync(_request, Any)).ReturnsAsync(MainResult<ContactRequestDetailWire>.Success(detail));
        var navigation = Services.GetRequiredService<NavigationManager>();

        navigation.NavigateTo($"/my/contact-requests/{_request:D}?notice=sent");
        var plain = Render<DetailsPage>(p => p.Add(c => c.Id, _request).AddCascadingValue(_http));
        plain.Find("[data-notice]").TextContent.ShouldBe($"Request sent. The {role} has 7 days to answer.");
        plain.Find("[data-waiting]").TextContent.ShouldBe($"The {role} has not answered yet. Your e-mail address is shared only if they accept.");

        navigation.NavigateTo($"/my/contact-requests/{_request:D}?confirm=withdraw");
        var confirm = Render<DetailsPage>(p => p.Add(c => c.Id, _request).AddCascadingValue(_http));
        confirm.Find("[data-confirm=withdraw] p").TextContent.ShouldBe($"Nothing is shared. The {role} is not told. You can send a new request for this listing after 24 hours.");
        confirm.Markup.ShouldNotContain("author", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S5")]
    public void RequestDetails_WithoutATarget_IsNeutral()
    {
        var detail = new ContactRequestDetailWire
        {
            Id = _request,
            Status = "Open",
            CreatedAt = new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero),
            ExpiresAt = new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
            Target = new ContactCardWire { Id = _listing, Available = false },
        };
        _main.Setup(m => m.GetContactRequestAsync(_request, Any)).ReturnsAsync(MainResult<ContactRequestDetailWire>.Success(detail));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/my/contact-requests/{_request:D}");

        var cut = Render<DetailsPage>(p => p.Add(c => c.Id, _request).AddCascadingValue(_http));

        cut.Find("[data-waiting]").TextContent.ShouldStartWith("The other person has not answered yet");
    }

    [Theory]
    [Trait("AC", "FEAT-014/S5")]
    [InlineData("Lost", "owner")]
    [InlineData("Found", "finder")]
    [InlineData(null, "other person")]
    public void Mapper_ConsentAndAttachmentRefusals_UseTheListingType(string? type, string role)
    {
        var consent = MainProblemMapper.MapContactCreate(
            new MainFailure(400, null, new Dictionary<string, string[]> { ["consent"] = ["consent.required"], ["attachments"] = ["attachments.required"] }, null, null, null),
            listingType: type);

        consent.Fields["consent"].ShouldBe([$"Please agree to share your e-mail if the {role} accepts."]);
        consent.Fields["attachments"].ShouldBe([$"Choose at least one of your listings so the {role} knows who is asking."]);
    }
}
