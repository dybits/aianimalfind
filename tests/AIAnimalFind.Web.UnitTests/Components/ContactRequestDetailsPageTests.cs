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
using DetailsPage = AIAnimalFind.Web.Components.Pages.My.ContactRequestDetails;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The request page (T34): the author's and the requester's view, the confirm step that only looks, the statuses, the e-mail lines and Not found.</summary>
public sealed class ContactRequestDetailsPageTests : WebTestContext
{
    private static readonly Guid _id = Guid.Parse("11111111-aaaa-4aaa-8aaa-111111111111");
    private static readonly Guid _target = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _m1 = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");
    private static readonly Guid _m2 = Guid.Parse("0b6e8f31-91c2-4a7d-b5e0-6d3c2f1a4e58");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<Microsoft.AspNetCore.Authentication.IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public ContactRequestDetailsPageTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();

        // The people of these tests have a verified address (FEAT-013), so the pages are the ones of FEAT-011; the unverified cases are in ContactEmailVerificationWebTests.
        _http.User = VerifiedUser();
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    private static ContactCardWire Card(Guid id, string title, bool available = true) =>
        available
            ? new ContactCardWire { Id = id, Title = title, Type = "Lost", Species = "Dog", AreaText = "Kaunas", OccurredOn = new DateOnly(2026, 10, 12), Available = true }
            : new ContactCardWire { Id = id, Available = false };

    private static ContactRequestDetailWire Author(string status = "Open", string? delivery = null, DateTimeOffset? closed = null) => new()
    {
        Id = _id,
        Status = status,
        CreatedAt = new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero),
        ExpiresAt = new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
        ClosedAt = closed,
        Target = Card(_target, "Found cat - Antakalnis"),
        Attached = [Card(_m1, "My lost dog Rex"), Card(_m2, "x", available: false)],
        EmailDelivery = delivery,
    };

    private static ContactRequestDetailWire Requester(string status = "Open", string? delivery = null, DateTimeOffset? closed = null) => new()
    {
        Id = _id,
        Status = status,
        CreatedAt = new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero),
        ExpiresAt = new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
        ClosedAt = closed,
        Target = Card(_target, "Found cat - Antakalnis"),
        EmailDelivery = delivery,
    };

    private void DetailReturns(ContactRequestDetailWire detail) =>
        _main.Setup(m => m.GetContactRequestAsync(_id, Any)).ReturnsAsync(MainResult<ContactRequestDetailWire>.Success(detail));

    private void DetailFails(MainFailure failure) =>
        _main.Setup(m => m.GetContactRequestAsync(_id, Any)).ReturnsAsync(MainResult<ContactRequestDetailWire>.Failed(failure));

    private IRenderedComponent<DetailsPage> RenderPage(string query = "")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/my/contact-requests/{_id:D}{query}");
        return Render<DetailsPage>(p => p.Add(c => c.Id, _id).AddCascadingValue(_http));
    }

    private void VerifyNothingAnswered()
    {
        _main.Verify(m => m.AcceptContactRequestAsync(It.IsAny<Guid>(), Any), Times.Never);
        _main.Verify(m => m.DeclineContactRequestAsync(It.IsAny<Guid>(), Any), Times.Never);
        _main.Verify(m => m.WithdrawContactRequestAsync(It.IsAny<Guid>(), Any), Times.Never);
    }

    // ---- the author's view ----

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S5")]
    [Trait("AC", "FEAT-011/US-2/S6")]
    public void Author_SeesTheTargetAndTheAttachedCards_WithLinks_AndTheNothingSharedText()
    {
        DetailReturns(Author());

        var cut = RenderPage();

        cut.Find("h1").TextContent.ShouldBe("Contact request");
        cut.Find("[data-target-section] a").GetAttribute("href").ShouldBe($"/listings/{_target:D}");
        var attached = cut.Find("[data-attached-section]").QuerySelectorAll("[data-contact-card]");
        attached.Length.ShouldBe(2);
        attached[0].QuerySelector("a")!.GetAttribute("href").ShouldBe($"/listings/{_m1:D}");
        attached[0].QuerySelector("a")!.TextContent.ShouldBe("My lost dog Rex");
        attached[1].TextContent.ShouldContain("No longer available");
        attached[1].QuerySelector("a").ShouldBeNull();
        cut.Find("[data-nothing-shared]").TextContent.ShouldBe("No e-mail or phone is shared until you accept.");
        cut.Find("[data-status]").TextContent.ShouldBe("Waiting for your answer");
        cut.Find("[data-dates]").TextContent.ShouldBe("Received on 28 October 2026 - Answer by 4 November 2026, 09:00 UTC");
        VerifyNothingAnswered();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S1")]
    [Trait("AC", "FEAT-011/US-2/S2")]
    public void Author_OpenRequest_OffersAcceptAndDeclineAsLinks_NotForms()
    {
        DetailReturns(Author());

        var cut = RenderPage();

        cut.Find("a[data-accept]").GetAttribute("href").ShouldBe($"/my/contact-requests/{_id:D}?confirm=accept#decision");
        cut.Find("a[data-accept]").TextContent.ShouldBe("Share my e-mail");
        cut.Find("a[data-decline]").GetAttribute("href").ShouldBe($"/my/contact-requests/{_id:D}?confirm=decline#decision");
        cut.FindAll("form").ShouldBeEmpty();
        cut.FindAll("a[data-withdraw]").ShouldBeEmpty();
        VerifyNothingAnswered();
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S4")]
    [Trait("AC", "FEAT-011/US-2/S7")]
    [InlineData("Accepted", "Accepted")]
    [InlineData("Declined", "Declined")]
    [InlineData("Expired", "Expired")]
    [InlineData("Cancelled", "Cancelled")]
    public void Author_ClosedRequest_ShowsTheStoredStatus_NoActionsAndNoForm(string status, string expected)
    {
        DetailReturns(Author(status, closed: new DateTimeOffset(2026, 10, 30, 8, 0, 0, TimeSpan.Zero)));

        var cut = RenderPage($"?confirm=accept#decision");

        cut.Find("[data-status]").TextContent.ShouldBe(expected);
        cut.FindAll("[data-actions]").ShouldBeEmpty();
        cut.FindAll("form").ShouldBeEmpty();
        cut.FindAll("[data-nothing-shared]").ShouldBeEmpty();
        cut.Find("[data-dates]").TextContent.ShouldBe("Received on 28 October 2026 - Closed on 30 October 2026");
    }

    // ---- the requester's view ----

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S1")]
    public void Requester_OpenRequest_SeesNoAttachedListings_NoAnswerButtons_AndCanCancel()
    {
        DetailReturns(Requester());

        var cut = RenderPage();

        cut.FindAll("[data-attached-section]").ShouldBeEmpty();
        cut.FindAll("a[data-accept], a[data-decline]").ShouldBeEmpty();
        cut.Find("a[data-withdraw]").GetAttribute("href").ShouldBe($"/my/contact-requests/{_id:D}?confirm=withdraw#decision");
        cut.Find("a[data-withdraw]").TextContent.ShouldBe("Cancel request");
        cut.Find("[data-waiting]").TextContent.ShouldContain("not answered yet");
        cut.Find("[data-status]").TextContent.ShouldBe("Open");
        cut.Find("[data-dates]").TextContent.ShouldBe("Sent on 28 October 2026 - Expires on 4 November 2026");
        cut.Find("a[data-back]").GetAttribute("href").ShouldBe("/my/contact-requests?box=sent");
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S2")]
    [Trait("AC", "FEAT-011/US-2/S3")]
    [Trait("AC", "FEAT-011/US-2/S4")]
    [InlineData("NotAccepted", "Not accepted")]
    [InlineData("Declined", "Not accepted")]
    [InlineData("Expired", "Not accepted")]
    [InlineData("Cancelled", "Not accepted")]
    [InlineData("Withdrawn", "Withdrawn")]
    [InlineData("Accepted", "Accepted")]
    public void Requester_ClosedRequest_NeverLearnsDeclinedFromExpired_NorWhenItEnded(string status, string expected)
    {
        DetailReturns(Requester(status, closed: new DateTimeOffset(2026, 10, 30, 8, 0, 0, TimeSpan.Zero)));

        var cut = RenderPage();

        cut.Find("[data-status]").TextContent.ShouldBe(expected);
        cut.Find("[data-dates]").TextContent.ShouldBe("Sent on 28 October 2026");
        cut.Markup.ShouldNotContain("Declined");
        cut.Markup.ShouldNotContain("Expired");
        cut.Markup.ShouldNotContain("30 October");
        cut.FindAll("[data-actions]").ShouldBeEmpty();
    }

    // ---- the confirm step ----

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S1")]
    [Trait("AC", "FEAT-011/US-2/S2")]
    [InlineData("accept", "Share your e-mail address?", "Share my e-mail")]
    [InlineData("decline", "Decline this request?", "Decline")]
    public void Author_ConfirmStep_IsAPostFormWithAntiforgery_AndAGetNeverAnswers(string action, string heading, string button)
    {
        DetailReturns(Author());

        var cut = RenderPage($"?confirm={action}");

        var section = cut.Find($"[data-confirm={action}]");
        section.QuerySelector("h2")!.TextContent.ShouldBe(heading);
        var form = section.QuerySelector("form")!;
        form.GetAttribute("method").ShouldBe("post");
        form.GetAttribute("action").ShouldBe($"/my/contact-requests/{_id:D}/{action}");
        form.HasAttribute("data-submit-once").ShouldBeTrue();
        form.QuerySelector("input[name=__RequestVerificationToken]")!.GetAttribute("value").ShouldBe(FakeAntiforgeryStateProvider.TokenValue);
        form.QuerySelector("button[type=submit]")!.TextContent.ShouldBe(button);
        form.QuerySelector("a[data-keep]")!.GetAttribute("href").ShouldBe($"/my/contact-requests/{_id:D}#decision");
        cut.FindAll("[data-actions]").ShouldBeEmpty();
        cut.FindAll("form").Count.ShouldBe(1);
        VerifyNothingAnswered();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S2")]
    public void Requester_WithdrawConfirmStep_IsAPostFormWithAntiforgery()
    {
        DetailReturns(Requester());

        var cut = RenderPage("?confirm=withdraw#decision");

        var form = cut.Find("[data-confirm=withdraw] form");
        form.GetAttribute("method").ShouldBe("post");
        form.GetAttribute("action").ShouldBe($"/my/contact-requests/{_id:D}/withdraw");
        form.QuerySelector("input[name=__RequestVerificationToken]").ShouldNotBeNull();
        form.QuerySelector("button[type=submit]")!.TextContent.ShouldBe("Cancel request");
        VerifyNothingAnswered();
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S9")]
    [InlineData("?confirm=withdraw", true)]
    [InlineData("?confirm=accept", false)]
    [InlineData("?confirm=decline", false)]
    [InlineData("?confirm=delete", true)]
    [InlineData("?confirm=ACCEPT", true)]
    [InlineData("?confirm=", false)]
    public void ConfirmStep_ForTheWrongPersonOrAnUnknownAction_ShowsThePlainPage(string query, bool author)
    {
        DetailReturns(author ? Author() : Requester());

        var cut = RenderPage(query);

        cut.FindAll("form").ShouldBeEmpty();
        cut.FindAll("[data-confirm]").ShouldBeEmpty();
        cut.Find("[data-actions]").ShouldNotBeNull();
        VerifyNothingAnswered();
    }

    // ---- notices ----

    [Theory]
    [InlineData("sent", "Request sent. The owner has 7 days to answer.", false)]
    [InlineData("accepted", "You shared your e-mail address. The requester gets it by e-mail, and you get theirs.", false)]
    [InlineData("declined", "The request was declined. Nothing was shared.", false)]
    [InlineData("withdrawn", "The request was cancelled.", false)]
    [InlineData("unchanged", "This request had been answered already. Nothing was changed.", false)]
    [InlineData("throttled", "Too many requests. Please wait a moment and try again.", true)]
    [InlineData("unavailable", "This is temporarily unavailable. Please try again in a moment.", true)]
    [InlineData("no-email", "We could not find the e-mail address of your account, so nothing was shared. Please sign out, sign in again and try once more.", true)]
    public void Notice_IsOneOfTheFixedSentences(string name, string expected, bool error)
    {
        var status = name switch { "accepted" or "unchanged" => "Accepted", "declined" => "Declined", "withdrawn" => "Withdrawn", _ => "Open" };
        DetailReturns(name == "declined" ? Author(status) : Requester(status));

        var notice = RenderPage($"?notice={name}").Find("[data-notice]");

        notice.TextContent.ShouldBe(expected);
        notice.GetAttribute("role").ShouldBe("status");
        notice.ClassList.Contains("notice-error").ShouldBe(error);
    }

    [Theory]
    [InlineData("sent", "Accepted")]
    [InlineData("accepted", "Open")]
    [InlineData("declined", "Expired")]
    [InlineData("withdrawn", "Open")]
    [InlineData("unchanged", "Open")]
    [InlineData("throttled", "Accepted")]
    [InlineData("unavailable", "NotAccepted")]
    [InlineData("no-email", "Accepted")]
    public void Notice_ThatDoesNotFitTheStatus_ShowsNothing(string name, string status)
    {
        DetailReturns(Requester(status));

        RenderPage($"?notice={name}").FindAll("[data-notice]").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("received", true)]
    [InlineData("sent", false)]
    [InlineData("whatever", false)]
    public void ExplicitBox_DecidesTheView_OverTheAttachedMember(string box, bool author)
    {
        DetailReturns(new ContactRequestDetailWire
        {
            Id = _id,
            Status = "Open",
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(7),
            Target = Card(_target, "Found cat"),
            Attached = box == "sent" ? [Card(_m1, "x")] : null,
            Box = box,
        });

        var cut = RenderPage();

        (cut.FindAll("a[data-accept]").Count == 1).ShouldBe(author);
        (cut.FindAll("a[data-withdraw]").Count == 1).ShouldBe(!author);
    }

    [Theory]
    [InlineData("?notice=<script>alert(1)</script>")]
    [InlineData("?notice=Your+account+was+hacked")]
    [InlineData("?notice=SENT")]
    [InlineData("?notice=")]
    public void Notice_WithAnyOtherValue_ShowsNothing(string query)
    {
        DetailReturns(Requester());

        var cut = RenderPage(query);

        cut.FindAll("[data-notice]").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("hacked");
        cut.Markup.ShouldNotContain("<script");
    }

    // ---- e-mail lines ----

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S1")]
    [InlineData("Pending", "Your e-mail is on its way. It can take a few minutes.")]
    [InlineData("Sent", "The e-mail was sent.")]
    [InlineData("Failed", "We could not send the e-mail. Please try again later.")]
    public void Accepted_ShowsTheDeliveryState_AndTheSpamFolderHint(string delivery, string expected)
    {
        DetailReturns(Author("Accepted", delivery));

        var cut = RenderPage();

        cut.Find("[data-delivery]").TextContent.ShouldBe(expected);
        cut.Find("[data-spam-hint]").TextContent.ShouldBe("If you do not see the e-mail, check your spam folder.");
    }

    [Fact]
    public void Accepted_WithoutAKnownDelivery_StillSaysCheckSpam()
    {
        DetailReturns(Requester("Accepted"));

        var cut = RenderPage();

        cut.FindAll("[data-delivery]").ShouldBeEmpty();
        cut.Find("[data-spam-hint]").ShouldNotBeNull();
    }

    [Fact]
    public void NotAccepted_ShowsNoEmailLines()
    {
        DetailReturns(Requester("NotAccepted", "Pending"));

        RenderPage().FindAll("[data-email-section]").ShouldBeEmpty();
    }

    // ---- FEAT-037: posters and the decision block

    private static ContactRequestDetailWire AuthorWith(params ContactCardWire[] attached) => new()
    {
        Id = _id,
        Status = "Open",
        CreatedAt = new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero),
        ExpiresAt = new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
        Target = Card(_target, "Found cat - Antakalnis"),
        Attached = [.. attached],
    };

    [Theory]
    [Trait("AC", "FEAT-037/US-2")]
    [InlineData(1, "cr-pair-one")]
    [InlineData(2, "cr-pair-many")]
    [InlineData(3, "cr-pair-many")]
    public void Author_SeesEveryAttachedListing_NoneCut_InTheLayoutOfTheirNumber(int count, string layout)
    {
        var attached = Enumerable.Range(0, count).Select(i => Card(Guid.NewGuid(), $"Lost dog {i}")).ToArray();
        DetailReturns(AuthorWith(attached));

        var cut = RenderPage();

        cut.Find("div.cr-pair").ClassList.ShouldContain(layout);
        cut.Find("[data-attached-section]").QuerySelectorAll("[data-contact-card]").Length.ShouldBe(count);
        cut.Find("[data-attached-section] h2").TextContent.ShouldBe("The requester's listings");
        cut.Find("[data-target-section] h2").TextContent.ShouldBe("Listing");
        cut.FindAll("span.cr-paw[aria-hidden=true]").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-2")]
    public void Sender_SeesTheTargetOnly_NoPawNoAttachedSection()
    {
        DetailReturns(Requester());

        var cut = RenderPage();

        cut.Find("div.cr-pair").ClassList.ShouldContain("cr-pair-solo");
        cut.FindAll(".cr-paw").ShouldBeEmpty();
        cut.FindAll("[data-attached-section]").ShouldBeEmpty();
        cut.FindAll("[data-contact-card]").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-2")]
    public void Poster_ShowsTypeSpeciesAreaDateAndSighting_AndAnUnavailableOneHasNoLinkNoType()
    {
        var sighting = new ContactCardWire { Id = _m1, Title = "Seen dog", Type = "Found", Species = "Dog", AreaText = "Vilnius", OccurredOn = new DateOnly(2026, 10, 14), SightingOnly = true, Available = true };
        DetailReturns(AuthorWith(sighting, Card(_m2, "x", available: false)));

        var cut = RenderPage();

        var posters = cut.Find("[data-attached-section]").QuerySelectorAll("[data-contact-card]");
        posters[0].QuerySelector(".badge-type-found")!.TextContent.ShouldBe("Found");
        posters[0].QuerySelector(".card-badges .badge")!.TextContent.ShouldBe("Dog");
        posters[0].QuerySelector(".meta")!.TextContent.ShouldBe("Vilnius, 14 October 2026");
        posters[0].QuerySelector("[data-sighting-label]").ShouldNotBeNull();
        posters[1].QuerySelector("[data-unavailable]")!.TextContent.ShouldBe("No longer available");
        posters[1].QuerySelector("a").ShouldBeNull();
        posters[1].QuerySelector("[class*=badge-type]").ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-2")]
    public void Decision_AlwaysHoldsTheStatusAndTheDates_InTheNightBlock_WithoutNoticeBoxes()
    {
        foreach (var status in new[] { "Open", "Accepted", "Declined" })
        {
            _main.Reset();
            DetailReturns(Author(status, closed: status == "Open" ? null : new DateTimeOffset(2026, 10, 30, 8, 0, 0, TimeSpan.Zero)));

            var block = RenderPage().Find("section#decision.night-case.cr-decision");

            block.QuerySelector("h2[data-status]")!.TextContent.ShouldBe(ContactTexts.StatusText(status, true));
            block.QuerySelector("[data-dates]").ShouldNotBeNull();
            block.QuerySelectorAll(".notice").ShouldBeEmpty();
            block.QuerySelector("h1").ShouldBeNull();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-2")]
    public void ConfirmStep_KeepsTheStatusAsASmallLine_TheHeadingIsTheQuestion_AndEverythingIsInsideTheBlock()
    {
        DetailReturns(Author());

        var cut = RenderPage("?confirm=decline");

        var block = cut.Find("section#decision");
        block.QuerySelector("p[data-status]")!.TextContent.ShouldBe("Waiting for your answer");
        block.QuerySelector("h2")!.TextContent.ShouldBe("Decline this request?");
        block.QuerySelectorAll("h2").Length.ShouldBe(1);
        block.QuerySelector("[data-confirm=decline] form")!.GetAttribute("action").ShouldBe($"/my/contact-requests/{_id:D}/decline");
        block.GetAttribute("aria-labelledby").ShouldBe("confirm-heading");
        cut.FindAll("[data-status]").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-2")]
    public void Page_StandsOnTheBoard_BackLinkFirst_NoticeAbovePosters_AndNoInlineStyleOrTransitionName()
    {
        DetailReturns(Author("Accepted"));

        var cut = RenderPage("?notice=unchanged");

        typeof(DetailsPage).GetCustomAttributes<LayoutAttribute>().ShouldHaveSingleItem().LayoutType.Name.ShouldBe("BleedLayout");
        var root = cut.Find("div.wrap-wide.my-page");
        root.FirstElementChild!.GetAttribute("data-back").ShouldNotBeNull();
        var order = root.Children.Select(c => c.GetAttribute("data-notice") is not null ? "notice" : c.ClassName ?? string.Empty).ToList();
        order.IndexOf("notice").ShouldBeLessThan(order.FindIndex(c => c.StartsWith("cr-pair", StringComparison.Ordinal)));
        order[^1].ShouldContain("cr-decision");
        cut.Find("[data-notice]").GetAttribute("role").ShouldBe("status");
        cut.Markup.ShouldNotContain("view-transition-name");
        cut.Markup.ShouldNotContain("style=");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-2")]
    public void NotFound_RendersOutsideThePageWrapper_NoDataAndStatus404()
    {
        DetailFails(new MainFailure(404, "contact-request-not-found", MainFailure.NoFieldErrors, null, null, null));

        var cut = RenderPage();

        cut.FindAll(".my-page, [data-decision], [data-contact-card]").ShouldBeEmpty();
        _http.Response.StatusCode.ShouldBe(404);
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-2")]
    public void Outage_KeepsTheLinkBackToTheList()
    {
        DetailFails(new MainFailure(503, null, MainFailure.NoFieldErrors, null, null, null));

        var cut = RenderPage();

        cut.Find("div.my-page a[href='/my/contact-requests']").TextContent.ShouldBe("Back to contact requests");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-2")]
    public void HostileText_InPosters_IsEncoded()
    {
        const string hostile = "<script>alert(1)</script><img src=x onerror=alert(1)>";
        var card = new ContactCardWire { Id = _m1, Title = hostile, Type = "Lost", Species = hostile, AreaText = hostile, Available = true };
        DetailReturns(AuthorWith(card));

        var cut = RenderPage();

        cut.FindAll("script").ShouldBeEmpty();
        cut.FindAll("img[onerror]").ShouldBeEmpty();
        cut.Find("[data-attached-section] a.card-title").TextContent.ShouldBe(hostile);
    }

    // ---- failures ----

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S9")]
    public void NotAParty_Gets404AndTheNotFoundPage_WithNoData()
    {
        DetailFails(new MainFailure(404, "contact-request-not-found", MainFailure.NoFieldErrors, null, null, null));

        var cut = RenderPage();

        cut.Find("h1").TextContent.ShouldBe("Page not found");
        cut.FindAll("[data-status], [data-target-section], form").ShouldBeEmpty();
        _http.Response.StatusCode.ShouldBe(404);
        VerifyNothingAnswered();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S9")]
    public void SessionEnded401_GoesToSignInAndBackToTheRequest()
    {
        DetailFails(new MainFailure(401, null, MainFailure.NoFieldErrors, null, null, null));

        RenderPage();

        Uri.ShouldContain("/login?returnUrl=" + System.Uri.EscapeDataString($"/my/contact-requests/{_id:D}"));
        Uri.ShouldContain("reason=session-ended");
    }

    [Fact]
    public void Forbidden403_GoesToAccessDenied()
    {
        DetailFails(new MainFailure(403, null, MainFailure.NoFieldErrors, null, null, null));

        RenderPage();

        Uri.ShouldEndWith("/access-denied");
    }

    [Theory]
    [InlineData(503, "Contact requests are temporarily unavailable. Please try again in a moment.", 503)]
    [InlineData(500, "Contact requests are temporarily unavailable. Please try again in a moment.", 503)]
    [InlineData(429, "Too many requests. Please wait a moment and try again.", 429)]
    public void Outage_IsOneFixedSentence_WithAMatchingStatus(int status, string expected, int pageStatus)
    {
        DetailFails(new MainFailure(status, null, MainFailure.NoFieldErrors, null, "00-abc", null));

        var cut = RenderPage();

        cut.Find("[data-unavailable]").TextContent.ShouldBe(expected);
        _http.Response.StatusCode.ShouldBe(pageStatus);
    }

    // ---- the page itself ----

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S9")]
    public void Page_IsProtected_AndHasTheAgreedRoute()
    {
        typeof(DetailsPage).GetCustomAttributes<AuthorizeAttribute>().ShouldHaveSingleItem();
        typeof(DetailsPage).GetCustomAttributes<AllowAnonymousAttribute>().ShouldBeEmpty();
        typeof(DetailsPage).GetCustomAttributes<RouteAttribute>().Select(r => r.Template).ShouldBe(["/my/contact-requests/{id:guid}"]);
    }

    [Fact]
    public void Markup_ShowsNoRawTextOfMain_AndEncodesTitles()
    {
        DetailReturns(new ContactRequestDetailWire
        {
            Id = _id,
            Status = "Open",
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(7),
            Target = Card(_target, "<img src=x onerror=alert(1)>"),
            Attached = [],
        });

        var cut = RenderPage();

        cut.FindAll("img[onerror]").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("secret");
    }
}
