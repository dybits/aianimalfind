using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Layout;
using AIAnimalFind.Web.Components.Pages.Admin.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using AdminIndex = AIAnimalFind.Web.Components.Pages.Admin.Index;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014 slice 12: the quiet /admin area: its own layout and navigation bar, the queue rows and the staff page panels.</summary>
public sealed class AdminDesignTests : WebTestContext
{
    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public AdminDesignTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<MainResultNavigation>();
        Services.AddSingleton<RedirectManager>();
    }

    private IRenderedComponent<AdminLayout> RenderLayout(string path, params string[] roles)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(path);
        return Render<AdminLayout>(p => p.AddCascadingValue(State(User("staff@example.com", roles))).Add(l => l.Body, "<p>x</p>"));
    }

    [Fact]
    [Trait("AC", "FEAT-014/S12")]
    public void Bar_ModeratorSeesTheStaffPages_AdminSeesAllOfThem()
    {
        RenderLayout("/admin/listings/reports", "Moderator").FindAll("nav.admin-bar[aria-label=Administration] a").Select(a => a.TextContent).ShouldBe(["Reported listings", "Matching feedback"]);
        RenderLayout("/admin/listings/reports", "Admin").FindAll("nav.admin-bar a").Select(a => a.TextContent).ShouldBe(["Reported listings", "Matching feedback", "Users and roles"]);
        RenderLayout("/admin/listings/reports", "User").FindAll("nav.admin-bar a").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-014/S12")]
    [InlineData("/admin/listings/reports", "Reported listings")]
    [InlineData("/admin/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10", "Reported listings")]
    [InlineData("/admin/match-feedback", "Matching feedback")]
    [InlineData("/admin/users", "Users and roles")]
    [InlineData("/admin/users?q=anna", "Users and roles")]
    public void Bar_MarksTheSectionThePersonIsIn(string path, string current)
    {
        var cut = RenderLayout(path, "Admin");

        cut.FindAll("nav.admin-bar a[aria-current=page]").Select(a => a.TextContent).ShouldBe([current]);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S12")]
    public void Bar_AtTheAdminIndex_MarksNothing()
    {
        RenderLayout("/admin", "Admin").FindAll("nav.admin-bar a[aria-current]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S12")]
    public void Layout_WrapsTheMainInTheShell_AndDrawsNoFooter()
    {
        var cut = RenderLayout("/admin", "Admin");

        cut.Find("div.admin-shell > nav.admin-bar").NextElementSibling!.ClassList.ShouldContain("page-admin");
        cut.FindAll("footer").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S12")]
    public void EveryAdminPage_UsesTheAdminLayout_AndNoOtherPageDoes()
    {
        var pages = typeof(AdminIndex).Assembly.GetTypes()
            .Where(t => t.GetCustomAttributes<RouteAttribute>().Any(r => r.Template.StartsWith("/admin", StringComparison.Ordinal)))
            .ToList();

        pages.Count.ShouldBe(5);
        pages.ShouldAllBe(t => t.GetCustomAttribute<LayoutAttribute>()!.LayoutType == typeof(AdminLayout));
        typeof(AdminIndex).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<LayoutAttribute>()?.LayoutType == typeof(AdminLayout))
            .ShouldAllBe(t => pages.Contains(t));
    }

    [Fact]
    [Trait("AC", "FEAT-014/S12")]
    public void AdminIndex_LinksAreTiles_WithTheSameAddresses()
    {
        var cut = Render<AdminIndex>();

        cut.Find("ul.link-tiles");
        cut.Find("a[href='/admin/users']").TextContent.ShouldBe("Users and roles");
        cut.Find("a[href='/admin/listings/reports']").TextContent.ShouldBe("Reported listings");
    }

    private IRenderedComponent<ModerationQueue> RenderQueue(MainResult<ModerationQueueWire> result)
    {
        _main.Setup(m => m.GetModerationQueueAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(result);
        Services.GetRequiredService<NavigationManager>().NavigateTo("/admin/listings/reports");
        return Render<ModerationQueue>(p => p.AddCascadingValue(_http));
    }

    [Fact]
    [Trait("AC", "FEAT-014/S12")]
    public void Queue_Rows_AreTitleWithBadge_ThenCountAndReasonsWithoutBullets()
    {
        var item = new ModerationQueueItemWire
        {
            ListingId = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10"),
            Title = "Found dog - Station Hill",
            Status = "Active",
            OpenReportCount = 3,
            OldestOpenReportAt = new DateTimeOffset(2026, 10, 29, 9, 0, 0, TimeSpan.Zero),
            Reasons = [new ReasonCountWire("Spam", 2), new ReasonCountWire("WrongInfo", 1)],
        };
        var cut = RenderQueue(MainResult<ModerationQueueWire>.Success(new ModerationQueueWire { Items = [item], Page = 1, PageSize = 20, Total = 1 }));

        cut.Find("ul.listing-list.admin-list[data-moderation-queue]").ShouldNotBeNull();
        var row = cut.Find("li.listing-row > div.queue-row");
        row.QuerySelector("div.queue-title > a")!.TextContent.ShouldBe("Found dog - Station Hill");
        row.QuerySelector("div.queue-title > .badge")!.TextContent.ShouldBe("Active");
        row.QuerySelector(":scope > p.hint [data-report-count]").ShouldNotBeNull();
        row.QuerySelectorAll(":scope > ul.reasons > li").Length.ShouldBe(2);
        cut.FindAll("img, .row-thumb").ShouldBeEmpty("the queue carries no photo id: no thumbnails");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S12")]
    public void Queue_States_UnavailableIsAnError_EmptyHasNoIcon()
    {
        var unavailable = RenderQueue(MainResult<ModerationQueueWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout)));
        unavailable.Find("p.notice.notice-error[data-moderation-unavailable]").ShouldNotBeNull();

        var empty = RenderQueue(MainResult<ModerationQueueWire>.Success(new ModerationQueueWire { Items = [], Page = 1, PageSize = 20, Total = 0 }));
        empty.Find("div.empty p.empty-title[data-queue-empty]").ShouldNotBeNull();
        empty.FindAll("div.empty svg").ShouldBeEmpty();
    }
}
