using System.Reflection;
using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Pages.Admin;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The staff page <c>/admin/match-feedback</c> (FEAT-034): the table, its states and who may open it.</summary>
public sealed class MatchFeedbackPageTests : WebTestContext
{
    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public MatchFeedbackPageTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.Request.ContentType = "application/x-www-form-urlencoded";
        _http.Request.Form = new FormCollection([]);
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    private static MainFailure Failure(int status, string? code = null) => new(status, code, new Dictionary<string, string[]>(), null, null, null);

    private static MatchFeedbackWeeklyWire Weeks(int confirmedLastWeek = 5, int rejectedLastWeek = 3)
    {
        var monday = new DateOnly(2026, 12, 7);
        return new MatchFeedbackWeeklyWire
        {
            Weeks =
            [
                .. Enumerable.Range(0, 12).Select(index => new MatchFeedbackWeekWire
                {
                    Week = $"2026-W{50 - index:00}",
                    WeekStart = monday.AddDays(-7 * index),
                    Confirmed = index == 1 ? confirmedLastWeek : 0,
                    Rejected = index == 1 ? rejectedLastWeek : 0,
                    Partial = index == 0,
                }),
            ],
            GeneratedAt = new DateTimeOffset(2026, 12, 8, 9, 30, 0, TimeSpan.Zero),
        };
    }

    private IRenderedComponent<MatchFeedback> RenderPage()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/admin/match-feedback");
        return Render<MatchFeedback>(p => p.AddCascadingValue(_http));
    }

    private void Returns(MatchFeedbackWeeklyWire wire) =>
        _main.Setup(m => m.GetMatchFeedbackWeeklyAsync(Any)).ReturnsAsync(MainResult<MatchFeedbackWeeklyWire>.Success(wire));

    private void Fails(MainFailure failure) =>
        _main.Setup(m => m.GetMatchFeedbackWeeklyAsync(Any)).ReturnsAsync(MainResult<MatchFeedbackWeeklyWire>.Failed(failure));

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S1")]
    public void Page_ShowsTwelveRowsNewestFirst_WithLabelMondayAndBothCounts()
    {
        Returns(Weeks());

        var cut = RenderPage();

        cut.FindAll("h1").Select(h => h.TextContent).ShouldBe(["Matching feedback"]);
        var rows = cut.FindAll("table[data-match-feedback] tbody tr");
        rows.Count.ShouldBe(12);
        rows[0].QuerySelector("th")!.TextContent.ShouldContain("2026-W50");
        rows[11].QuerySelector("th")!.TextContent.ShouldContain("2026-W39");
        var week49 = rows[1].QuerySelectorAll("th, td").Select(cell => cell.TextContent.Trim()).ToList();
        week49.ShouldBe(["2026-W49", "2026-11-30", "5", "3"]);
    }

    [Fact]
    [Trait("AC", "FEAT-034/NFR-Accessibility")]
    public void Table_HasACaption_AndRealHeaderCells()
    {
        Returns(Weeks());

        var cut = RenderPage();

        cut.Find("table caption").TextContent.ShouldBe("Matching feedback per ISO week (UTC)");
        cut.FindAll("thead th").Select(th => (th.TextContent, th.GetAttribute("scope"))).ShouldBe([("Week", "col"), ("Starts", "col"), ("Confirmed", "col"), ("Rejected", "col")]);
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S6")]
    public void OnlyTheNewestRow_SaysSoFar_AsText()
    {
        Returns(Weeks());

        var cut = RenderPage();

        cut.FindAll("[data-partial]").Count.ShouldBe(1);
        cut.Find("tbody tr:first-child [data-partial]").TextContent.ShouldBe("(so far)");
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S4")]
    public void WeeksWithoutEvents_AreShownAsZeros_NoGaps()
    {
        Returns(Weeks());

        var rows = RenderPage().FindAll("tbody tr");

        rows.Count.ShouldBe(12);
        rows[5].QuerySelectorAll("td").Select(td => td.TextContent).ShouldBe(["2026-11-02", "0", "0"]);
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S5")]
    public void WhenEverythingIsZero_TheNoteAppears_AndTheTwelveRowsStay()
    {
        Returns(Weeks(0, 0));

        var cut = RenderPage();

        cut.Find("[data-feedback-empty]").TextContent.ShouldBe("No match feedback yet");
        cut.FindAll("tbody tr").Count.ShouldBe(12);
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S5")]
    public void WhenThereIsFeedback_NoEmptyNote()
    {
        Returns(Weeks());

        RenderPage().FindAll("[data-feedback-empty]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-034/BR-3")]
    public void Page_StatesTheCountingRule_InOneSentence()
    {
        Returns(Weeks());

        RenderPage().Find("[data-feedback-rule]").TextContent.ShouldBe(
            "Rejected = current \"Not the same animal\" dismissals; confirmed = \"This is my pet\" / \"This is the pet I found\" confirmations. Weeks are ISO weeks in UTC.");
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S10")]
    public void Markup_HasNoIdentifierOrPersonalData()
    {
        Returns(Weeks());

        var markup = RenderPage().Markup;

        markup.ShouldNotContain("@");
        markup.ShouldNotMatch(@"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}");
        markup.ShouldNotContain("href=\"/admin/listings/");
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S11")]
    public void Main403_GoesToAccessDenied_AndShowsNoNumbers()
    {
        Fails(Failure(403));

        var cut = RenderPage();

        Uri.ShouldEndWith("/access-denied");
        cut.FindAll("table").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("2026-W");
    }

    [Theory]
    [Trait("AC", "FEAT-034/US-1/S8")]
    [InlineData(503, "role-check-unavailable")]
    [InlineData(503, "database-unavailable")]
    public void Main503_SaysModerationIsTemporarilyUnavailable_AndShowsNoNumbers(int status, string code)
    {
        Fails(Failure(status, code));

        var cut = RenderPage();

        cut.Find("[data-moderation-unavailable]").TextContent.ShouldBe("Moderation is temporarily unavailable. Try again later.");
        cut.FindAll("table").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("2026-W");
        _http.Response.StatusCode.ShouldBe(503);
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string>(), It.IsAny<AuthenticationProperties>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S12")]
    public void Main401_EndsTheSession_AndSendsThePersonToSignIn()
    {
        Fails(Failure(401));

        RenderPage();

        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), SessionCookie.Scheme, It.IsAny<AuthenticationProperties>()), Times.Once);
        Uri.ShouldContain("/login?returnUrl=");
    }

    // ---- who may open the page ----

    private static ClaimsPrincipal Principal(params string[] roles) =>
        SessionTicketFactory.CreatePrincipal(new AuthMe(Guid.NewGuid(), "staff@example.com", roles), "sid-feedback-0123456789");

    private static async Task<bool> PolicyAllowsAsync(ClaimsPrincipal principal)
    {
        using var host = SessionCookieHost.Create();
        var attributes = typeof(MatchFeedback).GetCustomAttributes<AuthorizeAttribute>().Cast<IAuthorizeData>().ToList();
        var policy = await AuthorizationPolicy.CombineAsync(host.Services.GetRequiredService<IAuthorizationPolicyProvider>(), attributes);
        return policy is not null && (await host.Services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(principal, policy)).Succeeded;
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S12")]
    public void Page_RequiresTheModeratorPolicy_IsNotAnonymous_AndHasTheRoute()
    {
        typeof(MatchFeedback).GetCustomAttributes<AuthorizeAttribute>().ShouldHaveSingleItem().Policy.ShouldBe(SessionCookie.ModeratorPolicy);
        typeof(MatchFeedback).GetCustomAttributes<AllowAnonymousAttribute>().ShouldBeEmpty();
        typeof(MatchFeedback).GetCustomAttributes<RouteAttribute>().Select(r => r.Template).ShouldBe(["/admin/match-feedback"]);
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S13")]
    public async Task Policy_ModeratorAndAdmin_Pass()
    {
        (await PolicyAllowsAsync(Principal("Moderator"))).ShouldBeTrue();
        (await PolicyAllowsAsync(Principal("Admin"))).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S11")]
    [Trait("AC", "FEAT-034/US-1/S12")]
    public async Task Policy_VisitorAndUser_AreRefused_SoNoCallIsMade()
    {
        (await PolicyAllowsAsync(new ClaimsPrincipal(new ClaimsIdentity()))).ShouldBeFalse();
        (await PolicyAllowsAsync(Principal("User"))).ShouldBeFalse();

        _main.Verify(m => m.GetMatchFeedbackWeeklyAsync(Any), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S13")]
    public void Page_UsesTheAdminLayout()
    {
        typeof(MatchFeedback).GetCustomAttribute<LayoutAttribute>()!.LayoutType.ShouldBe(typeof(AIAnimalFind.Web.Components.Layout.AdminLayout));
    }
}
