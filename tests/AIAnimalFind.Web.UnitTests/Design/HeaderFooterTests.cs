using System.Reflection;
using AIAnimalFind.Web.Components.Account;
using AIAnimalFind.Web.Components.Layout;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.Extensions.DependencyInjection;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014 slice 2: the header, the menu, the unverified banner and the footer.</summary>
public sealed class HeaderFooterTests : WebTestContext
{
    private IRenderedComponent<SiteHeader> Header(System.Security.Claims.ClaimsPrincipal principal) =>
        Render<SiteHeader>(p => p.AddCascadingValue(State(principal)));

    [Fact]
    [Trait("AC", "FEAT-014/S2")]
    public void Header_SignedOut_HasTheWordmarkAndCreateAccountAsAButton()
    {
        var cut = Header(Anonymous());

        cut.Find("a.brand").TextContent.ShouldBe("AIAnimalFind");
        cut.Find("a.brand .brand-hl").TextContent.ShouldBe("Find");
        var create = cut.Find("a.button.button-sm.nav-cta");
        create.GetAttribute("href").ShouldBe("/register");
        create.TextContent.ShouldBe("Create account");
        cut.Find("nav.header-nav").GetAttribute("aria-label").ShouldBe("Main");
        cut.Find("li.nav-push a").TextContent.ShouldBe("Sign in");
        cut.FindAll(".account-menu").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S2")]
    public void Header_SignedIn_PutsTheAccountInADisclosure_WithTheEmailYourAccountAndSignOut()
    {
        var cut = Header(User("anna.k@example.com", "User"));

        var account = cut.Find("li.nav-account > details.account-menu");
        account.QuerySelector("summary .visually-hidden")!.TextContent.ShouldBe("Account");
        account.QuerySelector("summary")!.GetAttribute("aria-label").ShouldBeNull();
        account.QuerySelector(".email")!.TextContent.ShouldBe("anna.k@example.com");
        account.QuerySelector("a[href='/account']")!.TextContent.ShouldBe("Your account");
        account.QuerySelector("form button")!.TextContent.ShouldBe("Sign out");
        cut.Find("li.nav-push a").GetAttribute("href").ShouldBe("/listings/new");
        cut.Find("li.nav-push a").ClassList.ShouldBe(["button", "button-sm", "nav-cta"]);
        cut.Find("button").TextContent.ShouldBe("Sign out");
    }

    [Theory]
    [Trait("AC", "FEAT-014/S2")]
    [InlineData("User", true)]
    [InlineData("Moderator", false)]
    [InlineData("Admin", false)]
    public void Header_TheWordUserAloneIsNotDrawn_ButStaffRolesAre(string role, bool hidden)
    {
        var roles = role == "User" ? new[] { "User" } : new[] { "User", role };
        var cut = Header(User("anna.k@example.com", roles));

        cut.Find("ul.roles[aria-label='Roles']").ClassList.Contains("roles-user-only").ShouldBe(hidden);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S2")]
    public void Header_ContactCount_ReadsAsPlainTextButIsDrawnAsAPill_OnlyAboveZero()
    {
        Badge.Waiting = 2;
        var cut = Header(User());

        var link = cut.Find("a[data-contact-link]");
        link.TextContent.ShouldBe("Contact requests (2)");
        link.QuerySelector(".count")!.TextContent.ShouldBe("(2)");
        link.QuerySelectorAll(".count .visually-hidden").Select(span => span.TextContent).ShouldBe(["(", ")"]);
        var summary = cut.Find("details.menu > summary");
        summary.QuerySelector(".summary-count")!.GetAttribute("aria-hidden").ShouldBe("true");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S2")]
    public void Header_ContactCount_NoPillAtZero()
    {
        Badge.Waiting = 0;
        var cut = Header(User());

        cut.Find("a[data-contact-link]").TextContent.ShouldBe("Contact requests");
        cut.FindAll(".count").ShouldBeEmpty();
        cut.Find("details.menu > summary").TextContent.ShouldBe("Menu");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S2")]
    public void Header_EveryNavigationLinkHasAnIconBeforeItsLabel_WithNoSpaceBetween()
    {
        var cut = Header(User("anna.k@example.com", "User", "Admin"));

        foreach (var link in cut.FindAll("a.nav-link:not(.brand)"))
        {
            link.FirstElementChild!.LocalName.ShouldBe("svg", link.TextContent);
            link.TextContent.ShouldBe(link.TextContent.Trim());
        }
    }

    [Fact]
    [Trait("AC", "FEAT-014/S2")]
    public void Banner_KeepsItsHooks_AndAddsTheInnerRowAndTheIcon()
    {
        var principal = User();
        var cut = Render<UnverifiedBanner>(p => p.AddCascadingValue(State(principal)));

        var banner = cut.Find("aside.unverified-banner.notice[role=status][data-unverified-banner]");
        banner.QuerySelector("div.banner-inner > svg")!.GetAttribute("aria-hidden").ShouldBe("true");
        banner.QuerySelector("a")!.GetAttribute("href").ShouldBe("/account/email-verification");
        cut.Markup.ShouldNotContain("style=");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S2")]
    public void Banner_VerifiedUser_ShowsNothing()
    {
        var principal = VerifiedUser();
        var cut = Render<UnverifiedBanner>(p => p.AddCascadingValue(State(principal)));

        cut.FindAll("aside").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S2")]
    public void Footer_SignedOut_LinksOnlyToPagesThatExist()
    {
        var cut = Render<SiteFooter>(p => p.AddCascadingValue(State(Anonymous())));

        cut.FindAll("nav[aria-label='Footer'] a").Select(a => (a.TextContent, a.GetAttribute("href"))).ShouldBe(
        [
            ("Browse", "/listings"),
            ("I lost a pet", "/listings/new?type=lost"),
            ("I found a pet", "/listings/new?type=found"),
            ("Sign in", "/login"),
            ("Create account", "/register"),
            ("Privacy", "/privacy"),
        ]);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S2")]
    public void Footer_SignedIn_OffersMyListingsInsteadOfSignIn_AndEndsWithPrivacy()
    {
        var cut = Render<SiteFooter>(p => p.AddCascadingValue(State(User())));

        cut.FindAll("nav[aria-label='Footer'] a").Select(a => a.TextContent).ShouldBe(["Browse", "I lost a pet", "I found a pet", "My listings", "Privacy"]);
        cut.Find(".brand").TextContent.ShouldBe("AIAnimalFind");
    }

    [Theory]
    [Trait("AC", "FEAT-015/US-2/S3")]
    [InlineData("/privacy", true)]
    [InlineData("/Privacy/", true)]
    [InlineData("/privacy?x=1#top", true)]
    [InlineData("/", false)]
    [InlineData("/listings", false)]
    public void Footer_PrivacyLink_IsMarkedAsTheCurrentPageOnlyOnThePrivacyPage(string path, bool current)
    {
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo(path);

        var cut = Render<SiteFooter>(p => p.AddCascadingValue(State(Anonymous())));

        var link = cut.Find("nav[aria-label='Footer'] a[href='/privacy']");
        link.GetAttribute("aria-current").ShouldBe(current ? "page" : null);
        cut.FindAll("nav[aria-label='Footer'] a[aria-current]").Count.ShouldBe(current ? 1 : 0);
    }

    [Theory]
    [Trait("AC", "FEAT-015/US-2/S5")]
    [InlineData(false)]
    [InlineData(true)]
    public void Footer_EveryLink_PointsToARoutableRazorPage(bool signedIn)
    {
        var routes = typeof(Program).Assembly.GetTypes()
            .SelectMany(type => type.GetCustomAttributes<Microsoft.AspNetCore.Components.RouteAttribute>())
            .Select(route => route.Template)
            .ToList();
        var cut = Render<SiteFooter>(p => p.AddCascadingValue(State(signedIn ? User() : Anonymous())));

        var hrefs = cut.FindAll("nav[aria-label='Footer'] a[href]").Select(a => a.GetAttribute("href")!.Split('?', '#')[0]).ToList();

        hrefs.ShouldContain("/privacy");
        foreach (var href in hrefs)
        {
            routes.ShouldContain(href, $"the footer links to {href}, but no page has that route");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-014/S2")]
    public void Layouts_MainAndBleedDrawTheFooter_AdminDoesNot()
    {
        Render<MainLayout>(p => p.AddCascadingValue(State(Anonymous())).Add(l => l.Body, "x")).FindAll("footer.site-footer").Count.ShouldBe(1);
        Render<BleedLayout>(p => p.AddCascadingValue(State(Anonymous())).Add(l => l.Body, "x")).FindAll("footer.site-footer").Count.ShouldBe(1);
        Render<ListingLayout>(p => p.AddCascadingValue(State(Anonymous())).Add(l => l.Body, "x")).FindAll("footer.site-footer").Count.ShouldBe(1);
        Render<AdminLayout>(p => p.AddCascadingValue(State(User("a@example.com", "Admin"))).Add(l => l.Body, "x")).FindAll("footer").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S2")]
    public void Stylesheet_LetsTheInlineHeaderShrinkAndWrap_SoThePageNeverScrollsSideways()
    {
        var css = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css")).Replace("\r\n", "\n", StringComparison.Ordinal);

        css.ShouldContain("    .header-nav {\n      flex: 1 1 auto;\n      min-width: 0;\n    }");
        css.ShouldContain("      flex-wrap: wrap;");
    }
}
