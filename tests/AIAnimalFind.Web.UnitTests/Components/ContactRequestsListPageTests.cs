using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using ListPage = AIAnimalFind.Web.Components.Pages.My.ContactRequests;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The Received / Sent lists (T33): tabs, rows per viewer, the confirm links, paging, the empty state and the failures.</summary>
public sealed class ContactRequestsListPageTests : WebTestContext
{
    private static readonly Guid _r1 = Guid.Parse("11111111-aaaa-4aaa-8aaa-111111111111");
    private static readonly Guid _l1 = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<Microsoft.AspNetCore.Authentication.IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public ContactRequestsListPageTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    private static ContactCardWire Target(Guid id, string title, bool available = true) =>
        available
            ? new ContactCardWire { Id = id, Title = title, Type = "Found", Species = "Cat", AreaText = "Vilnius", OccurredOn = new DateOnly(2026, 10, 14), ThumbnailPhotoId = Guid.Parse("11111111-1111-4111-8111-111111111111"), Available = true }
            : new ContactCardWire { Id = id, Available = false };

    private static ContactRequestItemWire Item(Guid id, string status, ContactCardWire target, string box, int? attached = null, string? delivery = null) => new()
    {
        Id = id,
        Box = box,
        Status = status,
        CreatedAt = new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero),
        ExpiresAt = new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
        Target = target,
        AttachedCount = attached,
        EmailDelivery = delivery,
    };

    private void ListReturns(string box, int page, int total, params ContactRequestItemWire[] items) =>
        _main.Setup(m => m.GetContactRequestsAsync(box, page, Any)).ReturnsAsync(MainResult<ContactRequestPageWire>.Success(
            new ContactRequestPageWire { Items = [.. items], Page = page, PageSize = 20, Total = total }));

    private IRenderedComponent<ListPage> RenderPage(string uri = "/my/contact-requests")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(uri);
        return Render<ListPage>(p => p.AddCascadingValue(_http));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S10")]
    public void Empty_SaysNoContactRequestsYet_OnBothTabs()
    {
        ListReturns("received", 1, 0);
        ListReturns("sent", 1, 0);

        RenderPage().Find("[data-empty]").TextContent.ShouldBe("No contact requests yet.");
        RenderPage("/my/contact-requests?box=sent").Find("[data-empty]").TextContent.ShouldBe("No contact requests yet.");
    }

    [Fact]
    public void Tabs_AreLinks_TheCurrentOneIsMarked_AndReceivedIsTheDefault()
    {
        ListReturns("received", 1, 0);

        var cut = RenderPage();

        cut.Find("nav[aria-label='Contact request lists']").ShouldNotBeNull();
        cut.Find("a[data-box-tab=received]").GetAttribute("aria-current").ShouldBe("page");
        cut.Find("a[data-box-tab=received]").GetAttribute("href").ShouldBe("/my/contact-requests?box=received");
        cut.Find("a[data-box-tab=sent]").HasAttribute("aria-current").ShouldBeFalse();
        cut.Find("a[data-box-tab=sent]").GetAttribute("href").ShouldBe("/my/contact-requests?box=sent");
        cut.Find("h1").TextContent.ShouldBe("Contact requests");
    }

    [Theory]
    [InlineData("/my/contact-requests?box=nonsense")]
    [InlineData("/my/contact-requests?box=SENT")]
    [InlineData("/my/contact-requests?box=%27%3Bdrop")]
    public void UnknownBox_IsTheReceivedList_AndNothingUncheckedGoesToMain(string uri)
    {
        ListReturns("received", 1, 0);

        RenderPage(uri);

        _main.Verify(m => m.GetContactRequestsAsync("received", 1, Any), Times.Once);
        _main.Verify(m => m.GetContactRequestsAsync(It.Is<string>(b => b != "received"), It.IsAny<int>(), Any), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S1")]
    [Trait("AC", "FEAT-011/US-2/S2")]
    public void Received_OpenRow_OffersAcceptAndDeclineAsLinksToTheConfirmStep_AndShowsTheAttachedCount()
    {
        ListReturns("received", 1, 1, Item(_r1, "Open", Target(_l1, "Found cat - Antakalnis"), "received", attached: 2));

        var cut = RenderPage();

        var row = cut.Find($"[data-request='{_r1:D}']");
        row.QuerySelector("[data-open]")!.GetAttribute("href").ShouldBe($"/my/contact-requests/{_r1:D}");
        row.QuerySelector("[data-open]")!.TextContent.ShouldBe("Found cat - Antakalnis");
        row.QuerySelector("[data-status]")!.TextContent.ShouldBe("Waiting for your answer");
        row.QuerySelector("[data-attached-count]")!.TextContent.ShouldBe("2 listings attached");
        row.QuerySelector("[data-accept]")!.GetAttribute("href").ShouldBe($"/my/contact-requests/{_r1:D}?confirm=accept#decision");
        row.QuerySelector("[data-accept]")!.TextContent.ShouldBe("Share my e-mail");
        row.QuerySelector("[data-decline]")!.GetAttribute("href").ShouldBe($"/my/contact-requests/{_r1:D}?confirm=decline#decision");
        row.QuerySelector("img")!.GetAttribute("src").ShouldBe($"/listing-photos/{_l1:D}/11111111-1111-4111-8111-111111111111/thumb");
        row.TextContent.ShouldContain("28 October 2026");
        cut.FindAll("form").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S7")]
    [InlineData("Accepted", "Accepted")]
    [InlineData("Declined", "Declined")]
    [InlineData("Expired", "Expired")]
    [InlineData("Cancelled", "Cancelled")]
    public void Received_ClosedRows_ShowTheStoredStatus_AndNoActions(string status, string expected)
    {
        ListReturns("received", 1, 1, Item(_r1, status, Target(_l1, "Found cat"), "received", attached: 1));

        var row = RenderPage().Find($"[data-request='{_r1:D}']");

        row.QuerySelector("[data-status]")!.TextContent.ShouldBe(expected);
        row.QuerySelectorAll("[data-row-actions]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S2")]
    public void Sent_OpenRow_OffersOnlyCancelRequest_AsALinkToTheConfirmStep()
    {
        ListReturns("sent", 1, 1, Item(_r1, "Open", Target(_l1, "Found cat"), "sent"));

        var row = RenderPage("/my/contact-requests?box=sent").Find($"[data-request='{_r1:D}']");

        row.QuerySelector("[data-status]")!.TextContent.ShouldBe("Open");
        row.QuerySelector("[data-withdraw]")!.GetAttribute("href").ShouldBe($"/my/contact-requests/{_r1:D}?confirm=withdraw#decision");
        row.QuerySelector("[data-withdraw]")!.TextContent.ShouldBe("Cancel request");
        row.QuerySelector("[data-accept]").ShouldBeNull();
        row.QuerySelector("[data-decline]").ShouldBeNull();
        row.QuerySelector("[data-attached-count]").ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S2")]
    [Trait("AC", "FEAT-011/US-2/S3")]
    [InlineData("NotAccepted", "Not accepted")]
    [InlineData("Declined", "Not accepted")]
    [InlineData("Expired", "Not accepted")]
    [InlineData("Cancelled", "Not accepted")]
    [InlineData("Withdrawn", "Withdrawn")]
    [InlineData("Accepted", "Accepted")]
    public void Sent_ClosedRows_NeverTellDeclinedFromUnanswered(string status, string expected)
    {
        ListReturns("sent", 1, 1, Item(_r1, status, Target(_l1, "Found cat"), "sent"));

        var cut = RenderPage("/my/contact-requests?box=sent");

        cut.Find("[data-status]").TextContent.ShouldBe(expected);
        cut.Markup.ShouldNotContain("Declined");
        cut.Markup.ShouldNotContain("Expired");
    }

    [Fact]
    public void Row_ForAListingThatIsNoLongerAvailable_SaysSoAndStillLinksToTheRequest()
    {
        ListReturns("sent", 1, 1, Item(_r1, "NotAccepted", Target(_l1, "ignored", available: false), "sent"));

        var row = RenderPage("/my/contact-requests?box=sent").Find($"[data-request='{_r1:D}']");

        row.QuerySelector("[data-open]")!.TextContent.ShouldBe("No longer available");
        row.QuerySelector("[data-open]")!.GetAttribute("href").ShouldBe($"/my/contact-requests/{_r1:D}");
        row.QuerySelector("img").ShouldBeNull();
    }

    [Theory]
    [InlineData("Pending", "Your e-mail is on its way. It can take a few minutes.")]
    [InlineData("Sent", "The e-mail was sent.")]
    [InlineData("Failed", "We could not send the e-mail. Please try again later.")]
    public void AcceptedRow_ShowsTheEmailDeliveryState(string delivery, string expected)
    {
        ListReturns("received", 1, 1, Item(_r1, "Accepted", Target(_l1, "Found cat"), "received", attached: 1, delivery: delivery));

        RenderPage().Find("[data-delivery]").TextContent.ShouldBe(expected);
    }

    [Theory]
    [InlineData("/my/contact-requests", 1, 45, true, false)]
    [InlineData("/my/contact-requests?page=2", 2, 45, true, true)]
    [InlineData("/my/contact-requests?page=3", 3, 45, false, true)]
    [InlineData("/my/contact-requests?page=0", 1, 45, true, false)]
    [InlineData("/my/contact-requests?page=99999", 1000, 45, false, true)]
    public void Paging_OffersPreviousAndNextOnlyWhereTheyLead(string uri, int expectedPage, int total, bool next, bool previous)
    {
        ListReturns("received", expectedPage, total, Item(_r1, "Open", Target(_l1, "Found cat"), "received", attached: 1));

        var cut = RenderPage(uri);

        cut.FindAll("a[data-next]").Count.ShouldBe(next ? 1 : 0);
        cut.FindAll("a[data-previous]").Count.ShouldBe(previous ? 1 : 0);
        _main.Verify(m => m.GetContactRequestsAsync("received", expectedPage, Any), Times.Once);
    }

    [Fact]
    public void Paging_KeepsTheBoxInTheLinks()
    {
        ListReturns("sent", 2, 45, Item(_r1, "Open", Target(_l1, "Found cat"), "sent"));

        var cut = RenderPage("/my/contact-requests?box=sent&page=2");

        cut.Find("a[data-next]").GetAttribute("href").ShouldBe("/my/contact-requests?box=sent&page=3");
        cut.Find("a[data-previous]").GetAttribute("href").ShouldBe("/my/contact-requests?box=sent");
    }

    [Fact]
    public void Paging_WithoutATotal_OffersNextOnlyOnAFullPage()
    {
        var full = Enumerable.Range(0, 20).Select(_ => Item(Guid.NewGuid(), "Open", Target(_l1, "Found cat"), "received", attached: 1)).ToArray();
        ListReturns("received", 1, 0, full);

        RenderPage().FindAll("a[data-next]").Count.ShouldBe(1);
    }

    [Theory]
    [InlineData(503, "Contact requests are temporarily unavailable. Please try again in a moment.", 503)]
    [InlineData(500, "Contact requests are temporarily unavailable. Please try again in a moment.", 503)]
    [InlineData(429, "Too many requests. Please wait a moment and try again.", 429)]
    public void Outage_IsCalm_AndHasTheMatchingStatus(int status, string expected, int pageStatus)
    {
        _main.Setup(m => m.GetContactRequestsAsync(It.IsAny<string>(), It.IsAny<int>(), Any))
            .ReturnsAsync(MainResult<ContactRequestPageWire>.Failed(new MainFailure(status, null, MainFailure.NoFieldErrors, null, null, null)));

        var cut = RenderPage();

        cut.Find("[data-list-message]").TextContent.ShouldBe(expected);
        cut.FindAll("[data-empty]").ShouldBeEmpty();
        _http.Response.StatusCode.ShouldBe(pageStatus);
    }

    [Fact]
    public void RefusedToken_EndsTheSession_AndComesBackToTheSameList()
    {
        _main.Setup(m => m.GetContactRequestsAsync("sent", 2, Any))
            .ReturnsAsync(MainResult<ContactRequestPageWire>.Failed(new MainFailure(401, null, MainFailure.NoFieldErrors, null, null, null)));

        RenderPage("/my/contact-requests?box=sent&page=2");

        Uri.ShouldContain("/login?returnUrl=" + System.Uri.EscapeDataString("/my/contact-requests?box=sent&page=2"));
        Uri.ShouldContain("reason=session-ended");
    }

    // ---- FEAT-037: the letters

    private const string Hostile = "<script>alert(1)</script><img src=x onerror=alert(1)>";

    [Theory]
    [Trait("AC", "FEAT-037/US-1")]
    [InlineData("NotAccepted")]
    [InlineData("Declined")]
    [InlineData("Expired")]
    [InlineData("Cancelled")]
    public void Sent_EndedLetters_AreIdenticalWhateverTheStoredStatus(string status)
    {
        var baseline = Letter("sent", "NotAccepted");

        Letter("sent", status).ShouldBe(baseline);
        baseline.ShouldContain("Not accepted");
        baseline.ShouldNotContain("data-deadline");
        baseline.ShouldNotContain("Expires on");
        baseline.ShouldNotContain("cr-postmark ok");
        baseline.ShouldNotContain("cr-postmark no");
    }

    private string Letter(string box, string status)
    {
        _main.Reset();
        ListReturns(box, 1, 1, Item(_r1, status, Target(_l1, "Found cat"), box));
        return RenderPage("/my/contact-requests?box=" + box).Find($"[data-request='{_r1:D}']").OuterHtml;
    }

    [Theory]
    [Trait("AC", "FEAT-037/US-1")]
    [InlineData("received", "Accepted", " ok")]
    [InlineData("received", "Declined", " no")]
    [InlineData("received", "Expired", "")]
    [InlineData("received", "Cancelled", "")]
    [InlineData("sent", "Accepted", " ok")]
    [InlineData("sent", "NotAccepted", "")]
    [InlineData("sent", "Declined", "")]
    [InlineData("sent", "Withdrawn", "")]
    public void Postmark_IsDrawnOnlyWhenEnded_AndItsColourFollowsTheBoxAndTheWord(string box, string status, string suffix)
    {
        ListReturns(box, 1, 1, Item(_r1, status, Target(_l1, "Found cat"), box, attached: box == "received" ? 1 : null));

        var postmark = RenderPage("/my/contact-requests?box=" + box).Find($"[data-request='{_r1:D}'] .cr-postmark");

        postmark.GetAttribute("class").ShouldBe("cr-postmark" + suffix);
        postmark.GetAttribute("aria-hidden").ShouldBe("true");
        postmark.TextContent.ShouldBe(ContactTexts.StatusText(status, box == "received"));
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-1")]
    public void OpenLetter_HasNoPostmark_ShowsTheDeadline_AndNoWireValueIsInAClassOrADataValue()
    {
        ListReturns("received", 1, 1, Item(_r1, "Open", Target(_l1, "Found cat"), "received", attached: 1));
        ListReturns("sent", 1, 1, Item(_r1, "Open", Target(_l1, "Found cat"), "sent"));

        var received = RenderPage().Find($"[data-request='{_r1:D}']");
        received.QuerySelector(".cr-postmark").ShouldBeNull();
        received.QuerySelector("[data-deadline]")!.TextContent.ShouldBe("Answer by 4 November 2026, 09:00 UTC");
        RenderPage("/my/contact-requests?box=sent").Find("[data-deadline]").TextContent.ShouldBe("Expires on 4 November 2026");

        foreach (var status in new[] { "Declined", "Expired", "Cancelled", "NotAccepted" })
        {
            var html = Letter(status == "NotAccepted" ? "sent" : "received", status);
            html.ShouldNotContain($"cr-{status.ToLowerInvariant()}");
            html.ShouldNotContain($"data-status=\"{status}\"");
            html.ShouldNotContain("data-deadline");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-1")]
    public void Letter_StampShowsThePhotoAndTheTypeWord_NeutralWhenUnavailableOrWithoutPhoto()
    {
        var noPhoto = new ContactCardWire { Id = _l1, Title = "Lost dog", Type = "Lost", Available = true };
        ListReturns("received", 1, 3,
            Item(_r1, "Open", Target(_l1, "Found cat"), "received", attached: 1),
            Item(Guid.Parse("22222222-aaaa-4aaa-8aaa-222222222222"), "Open", noPhoto, "received", attached: 1),
            Item(Guid.Parse("33333333-aaaa-4aaa-8aaa-333333333333"), "Open", Target(_l1, "x", available: false), "received", attached: 1));

        var letters = RenderPage().FindAll("li.cr-letter");

        letters[0].QuerySelector(".cr-stamp img")!.GetAttribute("alt").ShouldBe(string.Empty);
        letters[0].QuerySelector(".cr-stamp small")!.TextContent.ShouldBe("Found");
        letters[1].QuerySelector(".cr-stamp img").ShouldBeNull();
        letters[1].QuerySelector(".cr-stamp .no-photo")!.GetAttribute("aria-hidden").ShouldBe("true");
        letters[1].QuerySelector(".cr-stamp small")!.TextContent.ShouldBe("Lost");
        letters[2].QuerySelector(".cr-stamp small").ShouldBeNull();
        letters[2].QuerySelector(".cr-stamp .no-photo").ShouldNotBeNull();
        letters[2].QuerySelector("a.cr-title")!.TextContent.ShouldBe("No longer available");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-1")]
    public void Letter_LinksAreNamedByTitleAndStatus_AndTheActionsStartWithTheirVisibleWords()
    {
        ListReturns("received", 1, 1, Item(_r1, "Open", Target(_l1, "Found cat - Antakalnis"), "received", attached: 1));

        var row = RenderPage().Find($"[data-request='{_r1:D}']");

        var title = row.QuerySelector("a.cr-title")!;
        var ids = title.GetAttribute("aria-labelledby")!.Split(' ');
        ids.Length.ShouldBe(2);
        row.QuerySelector("#" + ids[0])!.GetAttribute("href").ShouldBe(title.GetAttribute("href"));
        row.QuerySelector("#" + ids[1])!.TextContent.ShouldBe("Waiting for your answer");
        row.QuerySelector("[data-accept]")!.GetAttribute("aria-label").ShouldBe("Share my e-mail: Found cat - Antakalnis");
        row.QuerySelector("[data-decline]")!.GetAttribute("aria-label").ShouldBe("Decline: Found cat - Antakalnis");
        row.QuerySelector(".cr-stamp")!.ParentElement!.GetAttribute("data-request").ShouldBe($"{_r1:D}");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-1")]
    public void Page_StandsOnTheBoard_TheHeadingIsOutsideTheNightAndNoViewTransitionNameIsSet()
    {
        ListReturns("received", 1, 1, Item(_r1, "Open", Target(_l1, "Found cat"), "received", attached: 1));

        var cut = RenderPage();

        typeof(ListPage).GetCustomAttributes<LayoutAttribute>().ShouldHaveSingleItem().LayoutType.Name.ShouldBe("BleedLayout");
        cut.Find("div.wrap-wide.my-page > h1.page-title").TextContent.ShouldBe("Contact requests");
        cut.Find("div.my-page > nav[aria-label='Contact request lists']").ShouldNotBeNull();
        cut.Find("ul.cr-letters[data-request-list]").ShouldNotBeNull();
        cut.Markup.ShouldNotContain("view-transition-name");
        cut.Markup.ShouldNotContain("style=");
        cut.Find("a[data-box-tab=received]").TextContent.ShouldBe("Received");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-1")]
    public void Letter_WithHostileText_IsEncodedInTitleLabelsAndStamp()
    {
        var target = new ContactCardWire { Id = _l1, Title = Hostile, Type = "Found", Species = Hostile, AreaText = Hostile, Available = true, ThumbnailPhotoId = Guid.Parse("11111111-1111-4111-8111-111111111111") };
        ListReturns("received", 1, 1, Item(_r1, "Open", target, "received", attached: 1));

        var cut = RenderPage();

        cut.FindAll("script").ShouldBeEmpty();
        cut.FindAll("img[onerror]").ShouldBeEmpty();
        cut.Find("a.cr-title").TextContent.ShouldBe(Hostile);
        cut.Find("[data-accept]").GetAttribute("aria-label").ShouldBe("Share my e-mail: " + Hostile);
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-1")]
    public void Empty_IsTheTapedBlockOnTheBoard()
    {
        ListReturns("received", 1, 0);

        var empty = RenderPage().Find("div.empty.my-empty.tape");

        empty.QuerySelector("[data-empty]")!.TextContent.ShouldBe("No contact requests yet.");
        RenderPage().FindAll("ul.cr-letters").ShouldBeEmpty();
    }

    [Fact]
    public void Page_IsProtected_AndHasTheAgreedRoute()
    {
        typeof(ListPage).GetCustomAttributes<AuthorizeAttribute>().ShouldHaveSingleItem();
        typeof(ListPage).GetCustomAttributes<AllowAnonymousAttribute>().ShouldBeEmpty();
        typeof(ListPage).GetCustomAttributes<RouteAttribute>().Select(r => r.Template).ShouldBe(["/my/contact-requests"]);
    }
}
