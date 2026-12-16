using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using DetailsPage = AIAnimalFind.Web.Components.Pages.My.ContactRequestDetails;
using ListPage = AIAnimalFind.Web.Components.Pages.My.ContactRequests;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>FEAT-029 T12: a request that came from a match confirmation is labelled "Match" in the lists and gets the match wording on its page.</summary>
public sealed class ContactRequestOriginTests : WebTestContext
{
    private static readonly Guid _id = Guid.Parse("11111111-aaaa-4aaa-8aaa-111111111111");
    private static readonly Guid _target = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _mine = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<Microsoft.AspNetCore.Authentication.IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public ContactRequestOriginTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.User = VerifiedUser();
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private static ContactCardWire Card(Guid id, string title) =>
        new() { Id = id, Title = title, Type = "Lost", Species = "Dog", AreaText = "Kaunas", OccurredOn = new DateOnly(2026, 10, 12), Available = true };

    private static ContactRequestItemWire Item(string? origin, string box) => new()
    {
        Id = _id,
        Box = box,
        Status = "Open",
        CreatedAt = new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero),
        ExpiresAt = new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
        Target = Card(_target, "Lost dog Rex"),
        AttachedCount = box == "received" ? 1 : null,
        Origin = origin,
    };

    private IRenderedComponent<ListPage> RenderList(string box, string? origin)
    {
        _main.Setup(m => m.GetContactRequestsAsync(box, 1, Any)).ReturnsAsync(MainResult<ContactRequestPageWire>.Success(
            new ContactRequestPageWire { Items = [Item(origin, box)], Page = 1, PageSize = 20, Total = 1 }));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/my/contact-requests?box={box}");
        return Render<ListPage>(p => p.AddCascadingValue(_http));
    }

    private IRenderedComponent<DetailsPage> RenderDetail(string? origin, bool author)
    {
        var detail = new ContactRequestDetailWire
        {
            Id = _id,
            Status = "Open",
            Box = author ? "received" : "sent",
            CreatedAt = new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero),
            ExpiresAt = new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
            Target = Card(_target, "Lost dog Rex"),
            Attached = author ? [Card(_mine, "Found dog")] : null,
            Origin = origin,
        };
        _main.Setup(m => m.GetContactRequestAsync(_id, Any)).ReturnsAsync(MainResult<ContactRequestDetailWire>.Success(detail));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/my/contact-requests/{_id:D}");
        return Render<DetailsPage>(p => p.Add(c => c.Id, _id).AddCascadingValue(_http));
    }

    [Theory]
    [InlineData("received")]
    [InlineData("sent")]
    [Trait("AC", "FEAT-029/US-2/S1")]
    public void List_AMatchRequest_IsLabelledMatch(string box)
    {
        var row = RenderList(box, "MatchConfirmation").Find("[data-request]");

        row.QuerySelector("[data-origin=match]")!.TextContent.ShouldBe("Match");
        row.QuerySelector("[data-status]")!.TextContent.ShouldNotBeNullOrEmpty();
    }

    [Theory]
    [InlineData("ListingContact")]
    [InlineData(null)]
    [InlineData("SomethingNew")]
    [Trait("AC", "FEAT-029/US-2/S1")]
    public void List_AListingContactOrAnUnknownOrigin_HasNoLabel(string? origin) =>
        RenderList("received", origin).FindAll("[data-origin]").ShouldBeEmpty();

    [Fact]
    [Trait("AC", "FEAT-037/US-2")]
    public void Detail_SenderOfAMatch_SaysTheAcceptSentenceOnce_AndOtherRequestsKeepTheirText()
    {
        var match = RenderDetail("MatchConfirmation", author: false);
        match.Find("[data-match-wording]").TextContent.ShouldBe("You said this is a match. Your e-mail address is shared only if they accept.");
        match.Find("[data-waiting]").TextContent.ShouldBe("The owner has not answered yet.");
        match.Find("#decision").TextContent.Split("shared only if they accept").Length.ShouldBe(2);

        RenderDetail("ListingContact", author: false).Find("[data-waiting]").TextContent.ShouldBe("The owner has not answered yet. Your e-mail address is shared only if they accept.");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-2/S1")]
    public void Detail_AuthorView_HasTheMatchLabelAndTheMatchWording_AndTheAttachedListing()
    {
        var cut = RenderDetail("MatchConfirmation", author: true);

        cut.Find("[data-origin=match]").TextContent.ShouldBe("Match");
        cut.Find("[data-match-wording]").TextContent.ShouldBe("Someone marked your listing as a match.");
        cut.Find("[data-attached-section]").TextContent.ShouldContain("Found dog");
        // The "nothing is shared" sentence is on the page exactly once (found in the local manual check).
        cut.Find("[data-nothing-shared]").ShouldNotBeNull();
        cut.Markup.Split("No e-mail or phone is shared until you accept").Length.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-2/S1")]
    public void Detail_RequesterView_HasTheMatchLabelAndItsOwnWording_AndNoAcceptControl()
    {
        var cut = RenderDetail("MatchConfirmation", author: false);

        cut.Find("[data-match-wording]").TextContent.ShouldBe("You said this is a match. Your e-mail address is shared only if they accept.");
        cut.FindAll("[data-attached-section]").ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ListingContact")]
    [Trait("AC", "FEAT-029/US-2/S1")]
    public void Detail_AListingContact_IsUnchanged(string? origin)
    {
        var cut = RenderDetail(origin, author: true);

        cut.FindAll("[data-origin]").ShouldBeEmpty();
        cut.FindAll("[data-match-wording]").ShouldBeEmpty();
        cut.Find("[data-nothing-shared]").ShouldNotBeNull();
    }

    [Fact]
    public void TheWireModel_ReadsTheOrigin_AndTellsAMatchRequest()
    {
        new ContactRequestDetailWire { Origin = "MatchConfirmation" }.IsMatchConfirmation.ShouldBeTrue();
        new ContactRequestDetailWire { Origin = "ListingContact" }.IsMatchConfirmation.ShouldBeFalse();
        new ContactRequestDetailWire().IsMatchConfirmation.ShouldBeFalse();
    }
}
