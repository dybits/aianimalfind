using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Layout;
using AIAnimalFind.Web.Components.Pages.Admin.Listings;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Components.Pages.My;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The report page, the moderation queue, the staff listing page and the report link / staff section of the detail page (D8, D9).</summary>
public sealed class ModerationPagesTests : WebTestContext
{
    private static readonly Guid _listingId = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _photoA = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");
    private static readonly Guid _reportId = Guid.Parse("7c1d0e52-9b3a-4e68-a0f4-6d2b8c5e1a93");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public ModerationPagesTests()
    {
        MainClientDefaults.NoMatches(_main);
        MainClientDefaults.NoStaffMatches(_main);
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _main.Setup(m => m.GetContactEligibilityAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ContactEligibilityWire>.Success(new ContactEligibilityWire { State = "Available" }));
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.Request.ContentType = "application/x-www-form-urlencoded";
        _http.Request.Form = new FormCollection([]);
    }

    private static MainFailure Failure(int status, string? code = null, TimeSpan? retryAfter = null, Dictionary<string, string[]>? errors = null) =>
        new(status, code, errors ?? [], retryAfter, null, null);

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    private static ListingDetailsWire Listing(bool author = false, bool staff = false, string status = "Active") => new()
    {
        Id = _listingId,
        Title = "Found cat - Antakalnis",
        Type = "Found",
        Species = "Cat",
        Status = status,
        AreaText = "Vilnius, Antakalnis",
        ApproximateLocation = new ApproximateLocationWire(54.7233, 25.3327, 500),
        OccurredOn = new DateOnly(2026, 10, 14),
        Description = "Friendly cat",
        HasChip = true,
        Photos = [new PhotoWire(_photoA, 0)],
        Viewer = new ViewerWire(author, staff),
        ExactLocation = author || staff ? new ExactLocationWire(54.723412, 25.332198, 500) : null,
        ChipNumber = author || staff ? "985112345678901" : null,
        AuthorEmail = staff ? "author@example.com" : null,
        Removal = status == "Removed" && (author || staff) ? new RemovalWire("Spam", null) : null,
    };

    private void ListingReturns(ListingDetailsWire listing) =>
        _main.Setup(m => m.GetListingAsync(_listingId, Any)).ReturnsAsync(MainResult<ListingDetailsWire>.Success(listing));

    private void ListingFails(MainFailure failure) =>
        _main.Setup(m => m.GetListingAsync(_listingId, Any)).ReturnsAsync(MainResult<ListingDetailsWire>.Failed(failure));

    // ---- report page ----

    private IRenderedComponent<ReportListing> RenderReport()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}/report");
        return Render<ReportListing>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http));
    }

    private static ReportListingInput ReportInputOf(IRenderedComponent<ReportListing> cut) =>
        typeof(ReportListing).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<ReportListingInput>();

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public void Report_Render_OffersTheFourReasonsAndAnOptionalCommentOfAtMost500Characters()
    {
        ListingReturns(Listing());

        var cut = RenderReport();

        cut.FindAll("h1").Select(h => h.TextContent).ShouldBe(["Report listing"]);
        cut.FindAll("input[type=radio][name='Input.Reason']").Select(r => r.GetAttribute("value")).ShouldBe(["OffensiveContent", "SpamOrScam", "WrongOrFake", "Other"]);
        cut.Markup.ShouldContain("Offensive content");
        cut.Markup.ShouldContain("Spam or scam");
        cut.Markup.ShouldContain("Wrong or fake information");
        cut.Find("textarea#comment").GetAttribute("maxlength").ShouldBe("500");
        cut.Find("label[for=comment]").TextContent.ShouldBe("Comment (optional)");
        cut.Find("button[type=submit]").TextContent.ShouldBe("Report listing");
        cut.Find("form").HasAttribute("data-submit-once").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public async Task Report_Submit_SendsTheReasonAndTheTrimmedCommentAndThanksThePerson()
    {
        ListingReturns(Listing());
        _main.Setup(m => m.ReportListingAsync(_listingId, "OffensiveContent", "bad photo", Any)).ReturnsAsync(MainResult<ReportedWire>.Success(new ReportedWire { Reported = true }));
        var cut = RenderReport();
        var input = ReportInputOf(cut);
        input.Reason = "OffensiveContent";
        input.Comment = "  bad photo  ";

        await cut.Find("form").SubmitAsync();

        cut.Find("[data-report-done]").TextContent.ShouldBe("Thank you, a moderator will review this");
        cut.FindAll("form").ShouldBeEmpty();
        _main.Verify(m => m.ReportListingAsync(_listingId, "OffensiveContent", "bad photo", Any), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public async Task Report_WithoutAComment_SendsNull()
    {
        ListingReturns(Listing());
        _main.Setup(m => m.ReportListingAsync(_listingId, "Other", null, Any)).ReturnsAsync(MainResult<ReportedWire>.Success(new ReportedWire { Reported = true }));
        var cut = RenderReport();
        var input = ReportInputOf(cut);
        input.Reason = "Other";
        input.Comment = "   ";

        await cut.Find("form").SubmitAsync();

        _main.Verify(m => m.ReportListingAsync(_listingId, "Other", null, Any), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-6/S1")]
    [InlineData(null, null, "Choose a reason.")]
    [InlineData("Scam", null, "Choose a reason.")]
    [InlineData("Other", "TOOLONG", "Use at most five hundred characters.")]
    public async Task Report_InvalidInput_ShowsTheMessageAndCallsNothing(string? reason, string? comment, string expected)
    {
        ListingReturns(Listing());
        var cut = RenderReport();
        var input = ReportInputOf(cut);
        input.Reason = reason;
        input.Comment = comment == "TOOLONG" ? new string('c', 501) : comment;

        await cut.Find("form").SubmitAsync();

        cut.Find("#report-errors").TextContent.ShouldContain(expected);
        _main.Verify(m => m.ReportListingAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(), Any), Times.Never);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-6/S2")]
    [Trait("AC", "FEAT-005/US-6/S4")]
    [InlineData(409, "already-reported", "You have already reported this listing")]
    [InlineData(429, "report-limit", "You have reached the limit of 10 reports per hour. Please try again later.")]
    [InlineData(503, "database-unavailable", "This is temporarily unavailable. Please try again in a moment.")]
    public async Task Report_RefusedByMain_ShowsOurOwnTextAndKeepsTheForm(int status, string code, string text)
    {
        ListingReturns(Listing());
        _main.Setup(m => m.ReportListingAsync(_listingId, It.IsAny<string>(), It.IsAny<string?>(), Any)).ReturnsAsync(MainResult<ReportedWire>.Failed(Failure(status, code)));
        var cut = RenderReport();
        ReportInputOf(cut).Reason = "Other";

        await cut.Find("form").SubmitAsync();

        cut.Find("#report-errors").TextContent.ShouldContain(text);
        cut.FindAll("form").Count.ShouldBe(1);
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string>(), It.IsAny<AuthenticationProperties>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S3")]
    public void Report_OwnListing_ShowsANoteAndNoForm()
    {
        ListingReturns(Listing(author: true));

        var cut = RenderReport();

        cut.Find(".notice").TextContent.ShouldBe("You cannot report your own listing.");
        cut.FindAll("form").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S3")]
    public async Task Report_Main403OwnListing_ShowsTheNoteInsteadOfTheAccessDeniedPage()
    {
        ListingReturns(Listing());
        _main.Setup(m => m.ReportListingAsync(_listingId, It.IsAny<string>(), It.IsAny<string?>(), Any)).ReturnsAsync(MainResult<ReportedWire>.Failed(Failure(403, "own-listing")));
        var cut = RenderReport();
        ReportInputOf(cut).Reason = "Other";

        await cut.Find("form").SubmitAsync();

        cut.Find(".notice").TextContent.ShouldBe("You cannot report your own listing.");
        Uri.ShouldNotContain("access-denied");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public void Report_ANotActiveListing_SaysSoAndHasNoForm()
    {
        ListingReturns(Listing(status: "Closed"));

        var cut = RenderReport();

        cut.Find(".notice").TextContent.ShouldBe("Only an active listing can be reported.");
        cut.FindAll("form").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public void Report_UnknownListing_IsNotFound_AndAnOutageIsUnavailable()
    {
        ListingFails(Failure(404));
        RenderReport().Find("h1").TextContent.ShouldBe(UiText.PageNotFound);

        ListingFails(Failure(410));
        RenderReport().Find("h1").TextContent.ShouldBe(UiText.PageNotFound);

        ListingFails(Failure(503));
        RenderReport().Find(".notice").TextContent.ShouldBe(UiText.ManageUnavailable);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S5")]
    public async Task Report_RefusedToken_EndsTheSessionAndGoesToSignIn()
    {
        ListingReturns(Listing());
        _main.Setup(m => m.ReportListingAsync(_listingId, It.IsAny<string>(), It.IsAny<string?>(), Any)).ReturnsAsync(MainResult<ReportedWire>.Failed(Failure(401)));
        var cut = RenderReport();
        ReportInputOf(cut).Reason = "Other";

        await cut.Find("form").SubmitAsync();

        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), SessionCookie.Scheme, It.IsAny<AuthenticationProperties>()), Times.Once);
        Uri.ShouldContain("/login?returnUrl=");
        Uri.ShouldContain("reason=session-ended");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S5")]
    public void Report_IsProtected_SoAVisitorIsSentToSignInBeforeAnythingIsRendered()
    {
        typeof(ReportListing).GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().ShouldNotBeNull().Policy.ShouldBeNull();
        typeof(ReportListing).GetCustomAttribute<Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute>().ShouldBeNull();
    }

    // ---- details: the report link and the staff section ----

    private IRenderedComponent<ListingDetails> RenderDetails(System.Security.Claims.ClaimsPrincipal? principal = null) =>
        Render<ListingDetails>(p =>
        {
            p.Add(c => c.Id, _listingId).AddCascadingValue(_http);
            if (principal is not null)
            {
                p.AddCascadingValue(State(principal));
            }
        });

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S1")]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public void Details_SignedInNonAuthor_SeesTheReportLink()
    {
        ListingReturns(Listing());

        var cut = RenderDetails(User());

        var link = cut.Find("[data-report-link] a");
        link.TextContent.ShouldBe("Report listing");
        link.GetAttribute("href").ShouldBe($"/listings/{_listingId:D}/report");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S5")]
    public void Details_Visitor_SeesSignInToReportWithTheReportPageAsTheWayBack()
    {
        ListingReturns(Listing());

        var cut = RenderDetails(Anonymous());

        var link = cut.Find("[data-report-link] a");
        link.TextContent.ShouldBe("Sign in to report");
        link.GetAttribute("href").ShouldBe($"/login?returnUrl={System.Uri.EscapeDataString($"/listings/{_listingId:D}/report")}");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S3")]
    public void Details_TheAuthor_HasNoReportOption()
    {
        ListingReturns(Listing(author: true));

        var cut = RenderDetails(User());

        cut.FindAll("[data-report-link]").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("Report listing");
        cut.Markup.ShouldNotContain("Sign in to report");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public void Details_AClosedListingViewedByTheAuthorOrStaff_OffersNoReport()
    {
        ListingReturns(Listing(staff: true, status: "Removed"));

        RenderDetails(User(roles: "Moderator")).FindAll("[data-report-link]").ShouldBeEmpty();
    }

    [Trait("AC", "FEAT-008/US-5/S5")]
    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public void Details_Staff_SeesARemovedListingWithTheReasonTheExactLocationAndTheAuthorEmail()
    {
        ListingReturns(Listing(staff: true, status: "Removed"));

        var cut = RenderDetails(User(roles: "Moderator"));

        cut.Find("[data-staff-notice]").TextContent.ShouldContain("removed: Spam");
        cut.Find("[data-staff-notice] a").GetAttribute("href").ShouldBe($"/admin/listings/{_listingId:D}");
        cut.Find("[data-exact-location]").TextContent.ShouldBe("54.723412, 25.332198");
        cut.Find("[data-author-email]").TextContent.ShouldBe("author@example.com");
        cut.Markup.ShouldContain("985112345678901");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public void Details_NonStaff_NeverGetsTheStaffSection()
    {
        ListingReturns(Listing());

        var cut = RenderDetails(User());

        cut.FindAll("[data-staff-notice]").ShouldBeEmpty();
        cut.FindAll("[data-exact-location]").ShouldBeEmpty();
        cut.FindAll("[data-author-email]").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("985112345678901");
    }

    // ---- my listings: a removed listing (US-3/S6) ----

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S6")]
    public void MyListings_ARemovedListing_ShowsStatusAndReasonAndNoEditOrReopen()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/my/listings");
        _main.Setup(m => m.GetMyListingsAsync(1, 20, Any)).ReturnsAsync(MainResult<MyListingsWire>.Success(new MyListingsWire
        {
            Items = [new MyListingWire { Id = _listingId, Title = "Found cat - Antakalnis", Type = "Found", Species = "Cat", Status = "Removed", AreaText = "Vilnius", OccurredOn = new DateOnly(2026, 10, 14), RemovalReason = "Offensive content" }],
            Page = 1,
            PageSize = 20,
            Total = 1,
        }));

        var cut = Render<MyListings>(p => p.AddCascadingValue(_http));

        cut.Find(".badge").TextContent.ShouldBe("Removed");
        cut.Find("[data-removal-reason]").TextContent.ShouldBe("Removed by a moderator - Offensive content");
        cut.FindAll("a").Select(a => a.GetAttribute("href")).ShouldNotContain(href => href != null && (href.Contains("/edit") || href.Contains("/reopen")));
        cut.FindAll("form").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S6")]
    public void Details_TheAuthorOfARemovedListing_SeesTheReasonAndNoEditOrReopenAction()
    {
        ListingReturns(Listing(author: true, status: "Removed"));

        var cut = RenderDetails(User());

        cut.Markup.ShouldContain("Removed by a moderator - Spam");
        cut.FindAll("[data-author-actions] a").Select(a => a.TextContent).ShouldBe(["Delete"]);
        cut.FindAll("[data-author-actions] form").ShouldBeEmpty();
    }

    // ---- header ----

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S5")]
    [InlineData("User", false)]
    [InlineData("Moderator", true)]
    [InlineData("Admin", true)]
    public void Header_ShowsTheModerationLinkToModeratorsAndAdminsOnly(string role, bool expected)
    {
        var cut = Render<SiteHeader>(p => p.AddCascadingValue(State(User("anna.k@example.com", role))));

        var links = cut.FindAll("a").Select(a => (a.TextContent, a.GetAttribute("href"))).ToList();
        links.Contains(("Moderation", "/admin/listings/reports")).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S7")]
    public void Header_AVisitor_NeverSeesModeration()
    {
        Render<SiteHeader>(p => p.AddCascadingValue(State(Anonymous()))).Markup.ShouldNotContain("Moderation");
    }

    // ---- queue ----

    private IRenderedComponent<ModerationQueue> RenderQueue(string uri = "/admin/listings/reports")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(uri);
        return Render<ModerationQueue>(p => p.AddCascadingValue(_http));
    }

    private static ModerationQueueItemWire QueueItem(int count = 3, string title = "Found cat - Antakalnis", Guid? id = null) => new()
    {
        ListingId = id ?? _listingId,
        Title = title,
        Type = "Found",
        Species = "Cat",
        Status = "Active",
        OpenReportCount = count,
        OldestOpenReportAt = new DateTimeOffset(2026, 10, 15, 8, 0, 0, TimeSpan.Zero),
        Reasons = [new ReasonCountWire("OffensiveContent", count - 1), new ReasonCountWire("Other", 1)],
    };

    private void QueueReturns(int total, params ModerationQueueItemWire[] items) =>
        _main.Setup(m => m.GetModerationQueueAsync(It.IsAny<int>(), 20, Any))
            .ReturnsAsync(MainResult<ModerationQueueWire>.Success(new ModerationQueueWire { Items = [.. items], Page = 1, PageSize = 20, Total = total }));

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S5")]
    public void Queue_ListsTheReportedListingsInTheOrderMainSentWithCountsAndReasons()
    {
        var second = Guid.Parse("6a1d3c8f-4b52-4e70-8d19-3c2e9f5a7b21");
        QueueReturns(2, QueueItem(3), QueueItem(1, "Lost dog - Zverynas", second));

        var cut = RenderQueue();

        cut.FindAll("h1").Select(h => h.TextContent).ShouldBe(["Reported listings"]);
        var rows = cut.FindAll("[data-moderation-queue] > li");
        rows.Count.ShouldBe(2);
        rows[0].QuerySelector("a")!.GetAttribute("href").ShouldBe($"/admin/listings/{_listingId:D}");
        rows[0].QuerySelector("a")!.TextContent.ShouldBe("Found cat - Antakalnis");
        rows[0].QuerySelector("[data-report-count]")!.TextContent.ShouldBe("3 open reports");
        rows[0].QuerySelectorAll(".reasons li").Select(li => li.TextContent).ShouldBe(["Offensive content (2)", "Other (1)"]);
        rows[1].QuerySelector("[data-report-count]")!.TextContent.ShouldBe("1 open report");
        rows[0].TextContent.ShouldContain("15 October 2026");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S5")]
    public void Queue_WithNoReports_SaysNoReportedListings()
    {
        QueueReturns(0);

        var cut = RenderQueue();

        cut.Find("[data-queue-empty]").TextContent.ShouldBe("No reported listings");
        cut.FindAll("[data-moderation-queue]").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S5")]
    [InlineData("/admin/listings/reports", 1, 45, false, true)]
    [InlineData("/admin/listings/reports?page=2", 2, 45, true, true)]
    [InlineData("/admin/listings/reports?page=3", 3, 45, true, false)]
    [InlineData("/admin/listings/reports?page=0", 1, 45, false, true)]
    [InlineData("/admin/listings/reports?page=99999", 1000, 45, true, false)]
    public void Queue_Asks20PerPage_AndLinksPreviousAndNext(string uri, int expectedPage, int total, bool previous, bool next)
    {
        _main.Setup(m => m.GetModerationQueueAsync(expectedPage, 20, Any))
            .ReturnsAsync(MainResult<ModerationQueueWire>.Success(new ModerationQueueWire { Items = [QueueItem()], Page = expectedPage, PageSize = 20, Total = total }));

        var cut = RenderQueue(uri);

        _main.Verify(m => m.GetModerationQueueAsync(expectedPage, 20, Any), Times.Once);
        cut.FindAll("a").Any(a => a.TextContent == "Previous page").ShouldBe(previous);
        cut.FindAll("a").Any(a => a.TextContent == "Next page").ShouldBe(next);
    }

    [Trait("AC", "FEAT-008/US-5/S6")]
    [Fact]
    [Trait("AC", "FEAT-005/US-7/S7")]
    public void Queue_Main403_GoesToTheAccessDeniedPage_AndShowsNoReportData()
    {
        _main.Setup(m => m.GetModerationQueueAsync(It.IsAny<int>(), It.IsAny<int>(), Any)).ReturnsAsync(MainResult<ModerationQueueWire>.Failed(Failure(403)));

        var cut = RenderQueue();

        Uri.ShouldEndWith("/access-denied");
        cut.Markup.ShouldNotContain("data-moderation-queue");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public void Queue_ARevokedModerator_Main403_IsAccessDenied()
    {
        _main.Setup(m => m.GetModerationQueueAsync(It.IsAny<int>(), It.IsAny<int>(), Any)).ReturnsAsync(MainResult<ModerationQueueWire>.Failed(Failure(403)));

        RenderQueue();

        Uri.ShouldEndWith("/access-denied");
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string>(), It.IsAny<AuthenticationProperties>()), Times.Never);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S9")]
    [InlineData(503, "role-check-unavailable")]
    [InlineData(503, "auth-keys-unavailable")]
    [InlineData(503, "database-unavailable")]
    public void Queue_WhenAuthCannotBeAsked_SaysModerationIsTemporarilyUnavailable_AndKeepsTheSession(int status, string code)
    {
        _main.Setup(m => m.GetModerationQueueAsync(It.IsAny<int>(), It.IsAny<int>(), Any)).ReturnsAsync(MainResult<ModerationQueueWire>.Failed(Failure(status, code)));

        var cut = RenderQueue();

        cut.Find("[data-moderation-unavailable]").TextContent.ShouldBe("Moderation is temporarily unavailable. Try again later.");
        _http.Response.StatusCode.ShouldBe(503);
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string>(), It.IsAny<AuthenticationProperties>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public void Queue_NoAnswerFromMain_IsTheSameText()
    {
        _main.Setup(m => m.GetModerationQueueAsync(It.IsAny<int>(), It.IsAny<int>(), Any)).ReturnsAsync(MainResult<ModerationQueueWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout)));

        RenderQueue().Find("[data-moderation-unavailable]").TextContent.ShouldBe(UiText.ModerationUnavailable);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S8")]
    public void Queue_RefusedToken_EndsTheSession_ToSignIn()
    {
        _main.Setup(m => m.GetModerationQueueAsync(It.IsAny<int>(), It.IsAny<int>(), Any)).ReturnsAsync(MainResult<ModerationQueueWire>.Failed(Failure(401)));

        RenderQueue();

        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), SessionCookie.Scheme, It.IsAny<AuthenticationProperties>()), Times.Once);
        Uri.ShouldContain("/login?returnUrl=");
    }

    [Trait("AC", "FEAT-008/US-5/S6")]
    [Fact]
    [Trait("AC", "FEAT-005/US-7/S7")]
    [Trait("AC", "FEAT-005/US-7/S8")]
    public void Pages_UseTheModeratorPolicy_SoAVisitorIsRedirectedAndAUserSeesAccessDenied()
    {
        foreach (var page in new[] { typeof(ModerationQueue), typeof(StaffListing) })
        {
            page.GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().ShouldNotBeNull().Policy.ShouldBe("Moderator");
            page.GetCustomAttribute<Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute>().ShouldBeNull();
        }
    }

    // ---- staff listing ----

    private static StaffListingWire Staff(string status = "Active", bool openReport = true, bool audit = false) => new()
    {
        Listing = Listing(staff: true, status: status),
        Reports =
        [
            new StaffReportWire(
                _reportId,
                "SpamOrScam",
                "looks like a scam",
                "reporter@example.com",
                new DateTimeOffset(2026, 10, 15, 8, 0, 0, TimeSpan.Zero),
                openReport ? null : new DateTimeOffset(2026, 10, 15, 9, 0, 0, TimeSpan.Zero),
                openReport ? null : "Removed"),
        ],
        Audit = audit ? [new AuditEntryWire("Removed", "Earlier reason", "mod@example.com", new DateTimeOffset(2026, 10, 15, 9, 0, 0, TimeSpan.Zero))] : [],
    };

    private void StaffReturns(StaffListingWire staff) =>
        _main.Setup(m => m.GetStaffListingAsync(_listingId, Any)).ReturnsAsync(MainResult<StaffListingWire>.Success(staff));

    private IRenderedComponent<StaffListing> RenderStaff(string query = "")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/admin/listings/{_listingId:D}{query}");
        return Render<StaffListing>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http));
    }

    private static ModerationReasonInput StaffInput(IRenderedComponent<StaffListing> cut, string name) =>
        typeof(StaffListing).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<ModerationReasonInput>();

    private static AngleSharp.Dom.IElement FormOf(IRenderedComponent<StaffListing> cut, string textareaId) =>
        cut.FindAll("form").Single(form => form.QuerySelector("#" + textareaId) is not null);

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S6")]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public void Staff_ShowsTheExactLocationTheAuthorEmailTheReportsWithReportersAndTheAudit()
    {
        StaffReturns(Staff("Removed", openReport: false, audit: true));

        var cut = RenderStaff();

        cut.Find("[data-exact-location]").TextContent.ShouldBe("54.723412, 25.332198");
        cut.Find("[data-author-email]").TextContent.ShouldBe("author@example.com");
        cut.Markup.ShouldContain("985112345678901");
        cut.Find("[data-removal]").TextContent.ShouldBe("Removed - Spam");
        var report = cut.Find("[data-reports] li");
        report.TextContent.ShouldContain("Spam or scam");
        report.TextContent.ShouldContain("looks like a scam");
        report.TextContent.ShouldContain("Listing removed");
        report.QuerySelector("[data-reporter]")!.TextContent.ShouldBe("Reported by reporter@example.com");
        var entry = cut.Find("[data-audit] li");
        entry.TextContent.ShouldContain("Removed");
        entry.TextContent.ShouldContain("mod@example.com");
        entry.TextContent.ShouldContain("Earlier reason");
        cut.Find("img").GetAttribute("src").ShouldBe($"/listing-photos/{_listingId:D}/{_photoA:D}/thumb");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void Staff_ActiveListingWithAnOpenReport_OffersRemoveAndDismissButNotRestore()
    {
        StaffReturns(Staff());

        var cut = RenderStaff();

        cut.Find("#remove-reason").GetAttribute("name").ShouldBe("RemoveInput.Reason");
        cut.Find("#remove-reason").GetAttribute("maxlength").ShouldBe("500");
        cut.Find("#dismiss-reason").GetAttribute("name").ShouldBe("DismissInput.Reason");
        cut.FindAll("#restore-reason").ShouldBeEmpty();
        cut.FindAll("button[type=submit]").Select(b => b.TextContent).ShouldBe(["Remove listing", "Dismiss reports"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S6")]
    public void Staff_ActiveListingWithoutReports_StillOffersRemove_AndNothingToDismiss()
    {
        StaffReturns(new StaffListingWire { Listing = Listing(staff: true), Reports = [], Audit = [] });

        var cut = RenderStaff();

        cut.Find("#remove-reason").ShouldNotBeNull();
        cut.FindAll("#dismiss-reason").ShouldBeEmpty();
        cut.Markup.ShouldContain("No reports.");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S2")]
    public void Staff_RemovedListing_OffersRestoreAndNotRemove()
    {
        StaffReturns(Staff("Removed", openReport: false));

        var cut = RenderStaff();

        cut.Find("#restore-reason").GetAttribute("name").ShouldBe("RestoreInput.Reason");
        cut.FindAll("#remove-reason").ShouldBeEmpty();
        cut.FindAll("#dismiss-reason").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task Staff_Remove_SendsTheTrimmedReasonAndGoesBackWithTheRemovedStatus()
    {
        StaffReturns(Staff());
        _main.Setup(m => m.RemoveListingAsync(_listingId, "Offensive content", Any)).ReturnsAsync(MainResult<StaffListingWire>.Success(Staff("Removed", openReport: false)));
        var cut = RenderStaff();
        StaffInput(cut, "RemoveInput").Reason = "  Offensive content  ";

        await FormOf(cut, "remove-reason").SubmitAsync();

        _main.Verify(m => m.RemoveListingAsync(_listingId, "Offensive content", Any), Times.Once);
        Uri.ShouldEndWith($"/admin/listings/{_listingId:D}?done=removed");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S2")]
    public async Task Staff_Restore_SendsTheReasonAndGoesBackWithTheRestoredStatus()
    {
        StaffReturns(Staff("Removed", openReport: false));
        _main.Setup(m => m.RestoreListingAsync(_listingId, "Reviewed, content is fine", Any)).ReturnsAsync(MainResult<StaffListingWire>.Success(Staff()));
        var cut = RenderStaff();
        StaffInput(cut, "RestoreInput").Reason = "Reviewed, content is fine";

        await FormOf(cut, "restore-reason").SubmitAsync();

        _main.Verify(m => m.RestoreListingAsync(_listingId, "Reviewed, content is fine", Any), Times.Once);
        Uri.ShouldEndWith("?done=restored");
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S3")]
    public async Task Staff_RestoreThatEndedClosedBecauseOfTheCap_GoesBackWithTheRestoredAsClosedStatus()
    {
        StaffReturns(Staff("Removed", openReport: false));
        _main.Setup(m => m.RestoreListingAsync(_listingId, "Reviewed, content is fine", Any))
            .ReturnsAsync(MainResult<StaffListingWire>.Success(new StaffListingWire { Listing = Staff().Listing, ActionNotice = "restored-as-closed-active-limit" }));
        var cut = RenderStaff();
        StaffInput(cut, "RestoreInput").Reason = "Reviewed, content is fine";

        await FormOf(cut, "restore-reason").SubmitAsync();

        Uri.ShouldEndWith("?done=restored-as-closed");
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S3")]
    public void Staff_RestoredAsClosedStatus_ShowsTheMessageInALiveRegion()
    {
        StaffReturns(Staff());

        var cut = RenderStaff("?done=restored-as-closed");

        var notice = cut.Find("[data-moderation-done]");
        notice.GetAttribute("role").ShouldBe("status");
        notice.TextContent.ShouldBe("Restored as Closed: the author already has 20 Active listings. The author can reopen it later.");
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S3")]
    public void Staff_AuditEntryWithAnOutcome_ShowsTheResultingStatusAndTheCapFlag()
    {
        var staff = Staff("Closed");
        staff = new StaffListingWire
        {
            Listing = staff.Listing,
            Reports = staff.Reports,
            Audit = [new AuditEntryWire("Restored", "Fine", "mod@example.com", new DateTimeOffset(2026, 10, 15, 9, 0, 0, TimeSpan.Zero), "Closed", true)],
        };
        StaffReturns(staff);

        var cut = RenderStaff();

        cut.Find("[data-audit] [data-audit-outcome]").TextContent.ShouldBe("Now Closed - active limit reached");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S3")]
    public async Task Staff_Dismiss_SendsTheReasonAndGoesBackWithTheDismissedStatus()
    {
        StaffReturns(Staff());
        _main.Setup(m => m.DismissReportsAsync(_listingId, "Reviewed, content is fine", Any)).ReturnsAsync(MainResult<StaffListingWire>.Success(Staff(openReport: false)));
        var cut = RenderStaff();
        StaffInput(cut, "DismissInput").Reason = "Reviewed, content is fine";

        await FormOf(cut, "dismiss-reason").SubmitAsync();

        _main.Verify(m => m.DismissReportsAsync(_listingId, "Reviewed, content is fine", Any), Times.Once);
        Uri.ShouldEndWith("?done=dismissed");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S4")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("TOOLONG")]
    public async Task Staff_WithoutAReasonOrWithMoreThan500Characters_ShowsAValidationErrorAndCallsNothing(string? reason)
    {
        StaffReturns(Staff());
        var cut = RenderStaff();
        StaffInput(cut, "RemoveInput").Reason = reason == "TOOLONG" ? new string('r', 501) : reason;

        await FormOf(cut, "remove-reason").SubmitAsync();

        cut.Find("#remove-reason").GetAttribute("aria-invalid").ShouldBe("true");
        cut.Find(".field-error").TextContent.ShouldBe("Enter a reason of at most five hundred characters.");
        _main.Verify(m => m.RemoveListingAsync(It.IsAny<Guid>(), It.IsAny<string>(), Any), Times.Never);
        Uri.ShouldNotContain("done=");
    }

    [Theory]
    [InlineData("removed", "The listing was removed.")]
    [InlineData("restored", "The listing was restored.")]
    [InlineData("dismissed", "The reports were dismissed.")]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void Staff_TheStatusWordOfTheRedirect_BecomesOurOwnText(string word, string text)
    {
        StaffReturns(Staff());

        RenderStaff("?done=" + word).Find("[data-moderation-done]").TextContent.ShouldBe(text);
    }

    [Theory]
    [InlineData("?done=<script>alert(1)</script>")]
    [InlineData("?done=Removed")]
    [InlineData("?done=")]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void Staff_AnyOtherStatusWord_ShowsNothing_SoTheUrlCannotInjectText(string query)
    {
        StaffReturns(Staff());

        var cut = RenderStaff(query);

        cut.FindAll("[data-moderation-done]").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("<script>");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S1")]
    [InlineData(409, "listing-not-removable", "This listing is already removed.")]
    [InlineData(409, "listing-modified", "This listing was changed elsewhere. Reload and try again.")]
    [InlineData(503, "role-check-unavailable", "Moderation is temporarily unavailable. Try again later.")]
    public async Task Staff_ActionRefusedByMain_ShowsOurOwnText(int status, string code, string text)
    {
        StaffReturns(Staff());
        _main.Setup(m => m.RemoveListingAsync(_listingId, It.IsAny<string>(), Any)).ReturnsAsync(MainResult<StaffListingWire>.Failed(Failure(status, code)));
        var cut = RenderStaff();
        StaffInput(cut, "RemoveInput").Reason = "Spam";

        await FormOf(cut, "remove-reason").SubmitAsync();

        cut.Find("[data-moderation-message]").TextContent.ShouldBe(text);
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string>(), It.IsAny<AuthenticationProperties>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task Staff_ARevokedModeratorActing_IsSentToAccessDenied()
    {
        StaffReturns(Staff());
        _main.Setup(m => m.RemoveListingAsync(_listingId, It.IsAny<string>(), Any)).ReturnsAsync(MainResult<StaffListingWire>.Failed(Failure(403)));
        var cut = RenderStaff();
        StaffInput(cut, "RemoveInput").Reason = "Spam";

        await FormOf(cut, "remove-reason").SubmitAsync();

        Uri.ShouldEndWith("/access-denied");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public void Staff_Main403OnTheRead_IsAccessDenied_AndAnOutageIsTheStoryText()
    {
        _main.Setup(m => m.GetStaffListingAsync(_listingId, Any)).ReturnsAsync(MainResult<StaffListingWire>.Failed(Failure(403)));
        RenderStaff();
        Uri.ShouldEndWith("/access-denied");

        _main.Setup(m => m.GetStaffListingAsync(_listingId, Any)).ReturnsAsync(MainResult<StaffListingWire>.Failed(Failure(503, "role-check-unavailable")));
        RenderStaff().Find("[data-moderation-unavailable]").TextContent.ShouldBe("Moderation is temporarily unavailable. Try again later.");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void Staff_UnknownListing_IsNotFound()
    {
        _main.Setup(m => m.GetStaffListingAsync(_listingId, Any)).ReturnsAsync(MainResult<StaffListingWire>.Failed(Failure(404)));

        RenderStaff().Find("h1").TextContent.ShouldBe(UiText.PageNotFound);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S8")]
    public void Staff_RefusedToken_EndsTheSession()
    {
        _main.Setup(m => m.GetStaffListingAsync(_listingId, Any)).ReturnsAsync(MainResult<StaffListingWire>.Failed(Failure(401)));

        RenderStaff();

        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), SessionCookie.Scheme, It.IsAny<AuthenticationProperties>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void Staff_UserTextIsEncoded_NeverRenderedAsMarkup()
    {
        var staff = Staff();
        staff.Reports![0] = staff.Reports[0] with { Comment = "<img src=x onerror=alert(1)>" };
        StaffReturns(staff);

        var cut = RenderStaff();

        cut.FindAll("img[src='x']").ShouldBeEmpty();
        cut.Find("[data-reports] li").TextContent.ShouldContain("<img src=x onerror=alert(1)>");
    }

    // ---- staff matches (FEAT-017 T28) ----

    private static MatchCardWire StaffCard(string kind) => new()
    {
        ListingId = Guid.Parse("c7a1e3f2-5b94-4d08-a6c1-9e2d4f8b0a37"),
        Kind = kind,
        Title = "Lost cat - Antakalnis",
        Type = "Lost",
        Species = "Cat",
        OccurredOn = new DateOnly(2026, 10, 15),
        AreaText = "Vilnius",
        ScorePercent = kind == "Chip" ? 100 : 77,
        DistanceBand = "Under1Km",
        DaysApart = 1,
        Reasons = [kind == "Chip" ? "SameMicrochip" : "SameSpecies"],
    };

    [Fact]
    [Trait("AC", "FEAT-017/US-10/S4")]
    public void Staff_Section_Renders_ForStaffOnly()
    {
        StaffReturns(Staff());
        _main.Setup(m => m.GetStaffMatchesAsync(_listingId, Any)).ReturnsAsync(MainResult<ListingMatchesWire>.Success(
            new ListingMatchesWire { AnalysisState = "Analysed", ChipItems = [StaffCard("Chip")], Items = [StaffCard("Vector")] }));

        var cut = RenderStaff();

        var section = cut.Find("[data-staff-matches]");
        section.QuerySelector("h2")!.TextContent.ShouldBe("Matches (staff)");
        section.QuerySelectorAll("[data-match-card]").Length.ShouldBe(2);
        section.QuerySelectorAll("form").Length.ShouldBe(0);
        section.TextContent.ShouldNotContain("985112345678901");
        typeof(StaffListing).GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false).Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single().Policy.ShouldBe("Moderator");
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-1/S4")]
    public void Staff_Section_NoPhoto_ShowsTheSameTextWithoutALink()
    {
        StaffReturns(Staff());
        _main.Setup(m => m.GetStaffMatchesAsync(_listingId, Any)).ReturnsAsync(MainResult<ListingMatchesWire>.Success(
            new ListingMatchesWire { AnalysisState = "NoPhoto", ChipItems = [], Items = [] }));

        var cut = RenderStaff();

        var hint = cut.Find("[data-staff-matches] [data-analysis-state=NoPhoto]");
        hint.TextContent.ShouldBe(UiText.AnalysisNoPhoto);
        cut.FindAll("[data-staff-matches] a[data-add-photo]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S12")]
    public void Staff_Section_ShowsEverySuggestionInTheOrderMainGave_WithNoRevealControl()
    {
        StaffReturns(Staff());
        var items = Enumerable.Range(0, 50).Select(i => new MatchCardWire { ListingId = Guid.NewGuid(), Kind = "Vector", Title = "Lost cat - Antakalnis", Type = "Lost", Species = "Cat", OccurredOn = new DateOnly(2026, 10, 15), AreaText = "Vilnius", ScorePercent = 95 - i, DistanceBand = "Under1Km", DaysApart = 1, Reasons = ["SameSpecies"] }).ToList();
        _main.Setup(m => m.GetStaffMatchesAsync(_listingId, Any)).ReturnsAsync(MainResult<ListingMatchesWire>.Success(
            new ListingMatchesWire { AnalysisState = "Analysed", ChipItems = [], Items = items, ShownTier = 3, HiddenCount = 0 }));

        var cut = RenderStaff();

        var scores = cut.FindAll("[data-staff-matches] [data-match-card] [data-score]").Select(score => score.TextContent).ToList();
        scores.Count.ShouldBe(50);
        scores.ShouldBe([.. Enumerable.Range(0, 50).Select(i => $"{95 - i}%")]);
        cut.FindAll("[data-show-less-likely], [data-match-counts]").ShouldBeEmpty();
        _main.Verify(m => m.GetMatchesAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-10/S4")]
    public void Staff_Section_Failure_DoesNotBreakPage()
    {
        StaffReturns(Staff());
        _main.Setup(m => m.GetStaffMatchesAsync(_listingId, Any)).ReturnsAsync(MainResult<ListingMatchesWire>.Failed(Failure(503)));

        var cut = RenderStaff();

        cut.Find("[data-staff-matches-unavailable]").TextContent.ShouldBe(UiText.StaffMatchesUnavailable);
        cut.Find("h1").TextContent.ShouldBe("Found cat - Antakalnis");
        cut.FindAll("[data-reports]").ShouldNotBeNull();
    }
}
