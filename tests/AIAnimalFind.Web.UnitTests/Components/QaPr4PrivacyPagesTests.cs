using System.Reflection;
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

/// <summary>QA edge cases for FEAT-008 PR 4 (US-5) on the Web side: the "coming soon" note for every status and viewer, no contact anywhere.</summary>
public sealed class QaPr4PrivacyPagesTests : WebTestContext
{
    private static readonly Guid _listingId = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _photo = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public QaPr4PrivacyPagesTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
    }

    private static ListingDetailsWire Listing(string status, string type, bool author, bool staff, string? authorEmail) => new()
    {
        Id = _listingId,
        Title = "Listing title",
        Type = type,
        Species = "Cat",
        Status = status,
        AreaText = "Vilnius, Antakalnis",
        ApproximateLocation = new ApproximateLocationWire(54.7233, 25.3327, 500),
        OccurredOn = new DateOnly(2026, 10, 14),
        Description = "Friendly cat",
        Photos = [new PhotoWire(_photo, 0)],
        WhereNow = type == "Found" ? new WhereNowWire("WithFinder", null) : null,
        Viewer = new ViewerWire(author, staff),
        ExactLocation = author || staff ? new ExactLocationWire(54.723412, 25.332198, 600) : null,
        Version = author ? "AAAAAAAAB9E=" : null,
        CloseReason = status == "Closed" ? "Reunited" : null,
        Removal = status == "Removed" ? new RemovalWire("Spam", null) : null,
        AuthorEmail = authorEmail,
    };

    private IRenderedComponent<ListingDetails> Render(ListingDetailsWire listing, bool signedIn, params string[] roles)
    {
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(listing));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}");
        return Render<ListingDetails>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http)
            .AddCascadingValue(State(signedIn ? User(roles: roles) : Anonymous())));
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-5/S2")]
    [Trait("AC", "FEAT-008/US-5/S1")]
    [InlineData("Active", "Found", false, false)]
    [InlineData("Active", "Lost", false, false)]
    [InlineData("Closed", "Found", false, false)]
    [InlineData("Closed", "Lost", true, false)]
    [InlineData("Active", "Found", true, false)]
    [InlineData("Active", "Lost", true, false)]
    [InlineData("Removed", "Found", true, false)]
    [InlineData("Removed", "Lost", false, false)]
    public void Details_ComingSoonNote_IsShownForEveryStatusTypeAndViewer_WithNoContactAnywhere(string status, string type, bool author, bool anonymous)
    {
        var cut = Render(Listing(status, type, author, staff: false, authorEmail: null), signedIn: !anonymous);

        cut.FindAll("[data-contact-coming-soon]").Count.ShouldBe(1);
        cut.Find("[data-contact-coming-soon]").TextContent.ShouldContain("Contact requests are coming soon");
        cut.Markup.ShouldNotContain("mailto:", Case.Insensitive);
        cut.Markup.ShouldNotContain("tel:", Case.Insensitive);
        cut.Markup.ShouldNotContain("Show my", Case.Insensitive);
        cut.Markup.ShouldNotContain("@", Case.Sensitive);
        cut.FindAll("input[type=tel], input[type=email], [data-contact], [data-contact-block]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S2")]
    public void Details_Anonymous_SeesTheNoteToo_AndNoLoginPromptForContact()
    {
        var cut = Render(Listing("Active", "Found", author: false, staff: false, authorEmail: null), signedIn: false);

        cut.Find("[data-contact-coming-soon]").TextContent.Trim().ShouldContain("coming soon");
        cut.FindAll("a[href^='/login']").Where(a => a.TextContent.Contains("contact", StringComparison.OrdinalIgnoreCase)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S5")]
    public void Details_Staff_SeesTheAccountEmail_OnlyInTheStaffSection()
    {
        var cut = Render(Listing("Active", "Found", author: false, staff: true, authorEmail: "author@example.com"), signedIn: true, "Moderator");

        cut.Find("[data-author-email]").TextContent.ShouldBe("author@example.com");
        cut.Find("section[aria-label='Staff only']").QuerySelector("[data-author-email]").ShouldNotBeNull();
        cut.Markup.ShouldNotContain("mailto:", Case.Insensitive);
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-5/S6")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Details_ANonStaffViewer_NeverSeesAnEmail_EvenIfAMisbehavingResponseCarriedOne(bool author, bool anonymous)
    {
        var cut = Render(Listing("Active", "Found", author, staff: false, authorEmail: "leaked@example.com"), signedIn: !anonymous);

        cut.Markup.ShouldNotContain("leaked@example.com");
        cut.FindAll("[data-author-email]").ShouldBeEmpty();
    }

    // ---- the form model and wire models carry no contact member ----------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S3")]
    public void ListingFormInput_HasNoContactMember_SoOldPostedFieldsAreDroppedByTheBinder()
    {
        typeof(ListingFormInput).GetProperties().Select(p => p.Name)
            .ShouldNotContain(n => n.Contains("Phone", StringComparison.OrdinalIgnoreCase) || n.Contains("ShowEmail", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Show", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S3")]
    public void ToFields_AndToEditFields_NeverCarryAContactKey_WhateverTheInput()
    {
        var input = new ListingFormInput
        {
            Type = "Found",
            Species = "Cat",
            OccurredOn = "2026-10-14",
            AreaText = "Vilnius, Antakalnis",
            Latitude = "54.7",
            Longitude = "25.3",
            RadiusMetres = "500",
            WhereNow = "WithFinder",
            Version = "AAAAAAAAB9E=",
        };

        foreach (var key in input.ToFields().Keys.Concat(input.ToEditFields(isFound: true).Keys))
        {
            key.ShouldNotBeOneOf("showEmail", "showPhone", "phone");
            key.ShouldNotContain("contact", Case.Insensitive);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S1")]
    public void WireModels_HaveNoPhoneOrEmailMember_ExceptTheStaffAccountEmails()
    {
        var allowed = new[] { "AuthorEmail", "ReporterEmail", "ActorEmail" };

        // FEAT-011: "EmailDelivery" is the state of an e-mail (Pending, Sent, Failed) on the contact request wires, never an address.
        static bool IsDeliveryState(Type type, string name) => name == "EmailDelivery" && type.Name.StartsWith("Contact", StringComparison.Ordinal);
        var types = typeof(ListingDetailsWire).Assembly.GetTypes()
            .Where(t => t.Namespace == typeof(ListingDetailsWire).Namespace && t.Name.EndsWith("Wire", StringComparison.Ordinal))
            .ToList();

        types.ShouldNotBeEmpty();
        foreach (var type in types)
        {
            type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name)
                .Where(n => n.Contains("Phone", StringComparison.OrdinalIgnoreCase) || n.Contains("Email", StringComparison.OrdinalIgnoreCase))
                .Where(n => !allowed.Contains(n) && !IsDeliveryState(type, n)).ShouldBeEmpty(type.Name);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S4")]
    public void TheApiClient_HasNoContactMethod_ExceptTheContactRequestCallsOfFeature011()
    {
        typeof(IMainApiClient).GetMethods().Select(m => m.Name).Where(n => n.Contains("Contact", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal).ShouldBe(AIAnimalFind.Web.UnitTests.Main.MainApiClientManageTests.ContactCalls.Order(StringComparer.Ordinal));
    }
}
