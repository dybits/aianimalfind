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

/// <summary>FEAT-037 QA: edge cases the developer tests do not pin (unknown status, no photo, paging bounds, long and unicode text, match sentence by status).</summary>
public sealed class ContactRequestQaGapTests : WebTestContext
{
    private static readonly Guid _id = Guid.Parse("11111111-aaaa-4aaa-8aaa-111111111111");
    private static readonly Guid _target = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _photo = Guid.Parse("11111111-1111-4111-8111-111111111111");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<Microsoft.AspNetCore.Authentication.IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public ContactRequestQaGapTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.User = VerifiedUser();
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private static ContactCardWire Card(string title = "Found cat", bool photo = true) =>
        new() { Id = _target, Title = title, Type = "Found", Species = "Cat", AreaText = "Vilnius", OccurredOn = new DateOnly(2026, 10, 14), ThumbnailPhotoId = photo ? _photo : null, Available = true };

    private static ContactRequestItemWire Item(string status, string box, ContactCardWire? target = null, int? attached = null, DateTimeOffset? expires = null) => new()
    {
        Id = _id,
        Box = box,
        Status = status,
        CreatedAt = new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero),
        ExpiresAt = expires ?? new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
        Target = target ?? Card(),
        AttachedCount = attached,
    };

    private IRenderedComponent<ListPage> RenderList(string box, int apiPage, string uri, params ContactRequestItemWire[] items)
    {
        _main.Setup(m => m.GetContactRequestsAsync(box, apiPage, Any)).ReturnsAsync(MainResult<ContactRequestPageWire>.Success(
            new ContactRequestPageWire { Items = [.. items], Page = apiPage, PageSize = 20, Total = items.Length }));
        Services.GetRequiredService<NavigationManager>().NavigateTo(uri);
        return Render<ListPage>(p => p.AddCascadingValue(_http));
    }

    private IRenderedComponent<DetailsPage> RenderDetails(ContactRequestDetailWire detail, string query = "")
    {
        _main.Setup(m => m.GetContactRequestAsync(_id, Any)).ReturnsAsync(MainResult<ContactRequestDetailWire>.Success(detail));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/my/contact-requests/{_id:D}{query}");
        return Render<DetailsPage>(p => p.Add(c => c.Id, _id).AddCascadingValue(_http));
    }

    private static ContactRequestDetailWire Detail(string status, string box, string? origin = null, ContactCardWire? target = null, List<ContactCardWire>? attached = null) => new()
    {
        Id = _id,
        Status = status,
        Box = box,
        Origin = origin,
        CreatedAt = new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero),
        ExpiresAt = new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
        Target = target ?? Card(),
        Attached = attached,
    };

    [Theory]
    [Trait("AC", "FEAT-037/US-1")]
    [InlineData("received", "Mystery")]
    [InlineData("sent", "Mystery")]
    [InlineData("received", "")]
    public void List_UnknownStatus_IsAnEndedLetterWithNeutralWords_AndNoWireValueAnywhere(string box, string status)
    {
        var cut = RenderList(box, 1, $"/my/contact-requests?box={box}", Item(status, box));

        cut.Find("[data-status]").TextContent.ShouldBe("Status unavailable");
        cut.Find("li.cr-letter").ClassList.ShouldContain("cr-ended");
        cut.FindAll("[data-row-actions]").ShouldBeEmpty();
        cut.Find(".cr-postmark").ClassList.ShouldBe(["cr-postmark"]);
        if (status.Length > 0)
        {
            cut.Markup.ShouldNotContain(status);
        }
    }

    [Theory]
    [Trait("AC", "FEAT-037/US-1")]
    [InlineData("?box=received&page=0", 1)]
    [InlineData("?box=received&page=-7", 1)]
    [InlineData("?box=received&page=99999", 1000)]
    public void List_PageNumberOutOfBounds_IsClampedBeforeMainIsAsked(string query, int expectedPage)
    {
        var cut = RenderList("received", expectedPage, "/my/contact-requests" + query, Item("Open", "received"));

        cut.FindAll("li.cr-letter").Count.ShouldBe(1);
        _main.Verify(m => m.GetContactRequestsAsync("received", expectedPage, Any), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-1")]
    public void List_AttachedCount_SaysOneListingAndThreeListings_AndIsAbsentInTheSentBox()
    {
        RenderList("received", 1, "/my/contact-requests?box=received", Item("Open", "received", attached: 1)).Find("[data-attached-count]").TextContent.ShouldBe("1 listing attached");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-1")]
    public void List_ThreeAttached_AndNoAttachedCountInTheSentBox()
    {
        RenderList("received", 1, "/my/contact-requests?box=received", Item("Open", "received", attached: 3)).Find("[data-attached-count]").TextContent.ShouldBe("3 listings attached");
        var sent = RenderList("sent", 1, "/my/contact-requests?box=sent", Item("Open", "sent"));
        sent.FindAll("[data-attached-count]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-1")]
    public void List_LongUnicodeTitle_IsShownWhole_ForLinkAndAccessibleName_NoPhotoMeansNeutralStamp()
    {
        var title = string.Concat(Enumerable.Repeat("Šuo ķeksis 犬 🐕‏עברית ", 40));
        var cut = RenderList("received", 1, "/my/contact-requests?box=received", Item("Open", "received", Card(title, photo: false)));

        cut.Find("a.cr-title").TextContent.ShouldBe(title);
        cut.Find("[data-decline]").GetAttribute("aria-label").ShouldBe("Decline: " + title);
        cut.FindAll(".cr-stamp img").ShouldBeEmpty();
        cut.Find(".cr-stamp .no-photo").GetAttribute("aria-hidden").ShouldBe("true");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-1")]
    public void List_OpenRowWithoutAnExpiryDate_StillRenders_WithoutADeadlineLine()
    {
        var item = new ContactRequestItemWire { Id = _id, Box = "received", Status = "Open", CreatedAt = DateTimeOffset.UnixEpoch, Target = Card() };

        var cut = RenderList("received", 1, "/my/contact-requests?box=received", item);

        cut.FindAll("[data-deadline]").ShouldBeEmpty();
        cut.Find("[data-accept]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-1")]
    public void List_DeadlineIsUtcAndDoesNotShiftWithAnOffset()
    {
        var late = new DateTimeOffset(2026, 3, 10, 0, 30, 0, TimeSpan.FromHours(2)); // 9 March 22:30 UTC
        var cut = RenderList("received", 1, "/my/contact-requests?box=received", Item("Open", "received", expires: late));

        cut.Find("[data-deadline]").TextContent.ShouldBe("Answer by 9 March 2026, 22:30 UTC");
    }

    [Theory]
    [Trait("AC", "FEAT-037/US-2")]
    [InlineData("received")]
    [InlineData("sent")]
    public void Details_UnknownStatus_ShowsNeutralWords_NoActionsAndNoWireValue(string box)
    {
        var cut = RenderDetails(Detail("Mystery", box));

        cut.Find("h2[data-status]").TextContent.ShouldBe("Status unavailable");
        cut.FindAll("[data-actions]").ShouldBeEmpty();
        cut.FindAll("[data-delivery]").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("Mystery");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-2")]
    public void Details_TargetNoLongerAvailable_SaysSo_PageStillOffersTheDecision()
    {
        var cut = RenderDetails(Detail("Open", "received", target: new ContactCardWire { Id = _target, Available = false }));

        cut.Find("[data-unavailable]").TextContent.ShouldBe("No longer available");
        cut.Find("[data-decline]").ShouldNotBeNull();
        cut.FindAll("a[href^='/listings/']").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-2")]
    public void Details_TargetWithoutPhoto_ShowsTheNeutralPlaceholder_NeverABrokenImage()
    {
        var cut = RenderDetails(Detail("Open", "sent", target: Card(photo: false)));

        cut.FindAll(".cr-poster img").ShouldBeEmpty();
        cut.Find(".cr-poster .no-photo").GetAttribute("aria-hidden").ShouldBe("true");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-2")]
    public void Details_SenderOfAMatchRequest_ReadsTheMatchSentenceThenTheShortWait_OnlyWhileOpen()
    {
        var open = RenderDetails(Detail("Open", "sent", origin: "MatchConfirmation"));
        open.Find("[data-match-wording]").TextContent.ShouldBe(ContactTexts.MatchRequestRequesterText);
        open.Find("[data-waiting]").TextContent.ShouldBe("The finder has not answered yet.");

        var plain = RenderDetails(Detail("Open", "sent"));
        plain.FindAll("[data-match-wording]").ShouldBeEmpty();
        plain.Find("[data-waiting]").TextContent.ShouldContain("shared only if they accept");

        var ended = RenderDetails(Detail("NotAccepted", "sent", origin: "MatchConfirmation"));
        ended.FindAll("[data-match-wording]").ShouldBeEmpty();
        ended.FindAll("[data-waiting]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-2")]
    public void Details_SentMatchWithoutAKnownTargetType_StillHasAWaitingSentence()
    {
        var target = Card();
        target = new ContactCardWire { Id = target.Id, Title = target.Title, Type = null, Available = true };

        var cut = RenderDetails(Detail("Open", "sent", origin: "MatchConfirmation", target: target));

        cut.Find("[data-waiting]").TextContent.ShouldEndWith("has not answered yet.");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-2")]
    public void Details_ConfirmLinksAndKeepLink_AllLandOnTheDecisionBlock_AndTheBlockHasThatId()
    {
        var cut = RenderDetails(Detail("Open", "received"));

        cut.Find("section#decision").ShouldNotBeNull();
        foreach (var selector in new[] { "[data-accept]", "[data-decline]" })
        {
            cut.Find(selector).GetAttribute("href")!.ShouldEndWith("#decision");
        }

        var confirm = RenderDetails(Detail("Open", "received"), "?confirm=decline");
        confirm.Find("[data-keep]").GetAttribute("href").ShouldBe($"/my/contact-requests/{_id:D}#decision");
    }
}
