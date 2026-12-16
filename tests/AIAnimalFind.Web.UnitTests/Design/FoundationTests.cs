using AIAnimalFind.Web.Components.Layout;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014 slice 1: the icon, the three layouts, the self-hosted font and the images that the sheet needs.</summary>
public sealed class FoundationTests : WebTestContext
{
    private static string Wwwroot(params string[] parts) => Path.Combine([SourceTree.WebProject, "wwwroot", .. parts]);

    private static string Css() => File.ReadAllText(Wwwroot("css", "site.css")).Replace("\r\n", "\n", StringComparison.Ordinal);

    [Fact]
    [Trait("AC", "FEAT-014/S1")]
    public void Icon_IsAHiddenDecorationWithoutText_PointingAtTheSprite()
    {
        var cut = Render<Icon>(p => p.Add(i => i.Name, "search"));

        var svg = cut.Find("svg");
        svg.GetAttribute("aria-hidden").ShouldBe("true");
        svg.GetAttribute("focusable").ShouldBe("false");
        svg.GetAttribute("class").ShouldBe("i");
        cut.Find("use").GetAttribute("href").ShouldBe("/img/icons.svg#i-search");
        cut.Markup.ShouldNotContain("style=");
        cut.Find("svg").TextContent.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S1")]
    public void Icon_WithAClass_AddsItNextToI()
    {
        var cut = Render<Icon>(p => p.Add(i => i.Name, "chev-down").Add(i => i.Class, "chev"));

        cut.Find("svg").GetAttribute("class").ShouldBe("i chev");
    }

    [Theory]
    [Trait("AC", "FEAT-014/S1")]
    [InlineData("bleed", "page-bleed")]
    [InlineData("admin", "page-admin")]
    public void TheOtherLayouts_KeepTheSkipLinkHeaderAndFocusableMain(string layout, string mainClass)
    {
        IRenderedComponent<Microsoft.AspNetCore.Components.LayoutComponentBase> cut = layout == "bleed"
            ? Render<BleedLayout>(p => p.AddCascadingValue(State(Anonymous())).Add(l => l.Body, "<p id=\"body\">x</p>"))
            : Render<AdminLayout>(p => p.AddCascadingValue(State(User("a@example.com", "Admin"))).Add(l => l.Body, "<p id=\"body\">x</p>"));

        cut.Find("a.skip-link").GetAttribute("href").ShouldBe("#main");
        cut.Find("header.site-header").ShouldNotBeNull();
        var main = cut.Find("main");
        main.Id.ShouldBe("main");
        main.GetAttribute("tabindex").ShouldBe("-1");
        main.ClassList.ShouldContain(mainClass);
        main.QuerySelector("#body").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void ListingLayout_HasTheSkipLinkTheNightHeaderTheBackStripOneMainAndOneFooter()
    {
        var cut = Render<ListingLayout>(p => p.AddCascadingValue(State(Anonymous())).Add(l => l.Body, "<p id=\"body\">x</p>"));

        cut.Find("a.skip-link").GetAttribute("href").ShouldBe("#main");
        cut.FindAll("div.listing-shell > div.night.night-wide > header.site-header").Count.ShouldBe(1);
        var back = cut.Find("div.night > div.top.strip a.link-back");
        back.GetAttribute("href").ShouldBe("/listings");
        back.TextContent.ShouldBe("Back to listings");
        var main = cut.Find("main");
        main.Id.ShouldBe("main");
        main.GetAttribute("tabindex").ShouldBe("-1");
        main.ClassList.ShouldContain("page-bleed");
        main.QuerySelector("#body").ShouldNotBeNull();
        cut.FindAll("main").Count.ShouldBe(1);
        cut.FindAll("footer.site-footer").Count.ShouldBe(1);
        cut.Markup.ShouldNotContain("style=");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void SiteCss_NightHeaderAndBoardRules_ArePresentScopedAndFollowTheHouseRules()
    {
        var css = Css();

        css.ShouldContain(".night {");
        css.ShouldContain("--cx: max(0px, (100vw - 76rem) / 2);");
        css.ShouldNotContain("--cx: max(0px, (100vw - 92rem)");
        css.ShouldContain(".board-grid {");
        css.ShouldContain("grid-template-columns: minmax(0, 30fr) minmax(0, 31fr) 23rem;");
        css.ShouldContain("background: rgba(255, 246, 214, .86);");
        css.ShouldNotContain("data:image/svg+xml;base64");
        css.ShouldNotContain(".hero-photo");
        css.ShouldNotContain(".details-grid");
        css.ShouldNotContain(".night-top");
        css.ShouldNotContain(".page-band");
        File.ReadAllText(Wwwroot("img", "city-houses.svg")).ShouldNotContain("href=");
    }

    private static readonly string[] _layerNames = ["night-sky", "night-houses", "night-lamps"];

    private string LayoutMarkup(string name, bool signedIn = false)
    {
        var state = State(signedIn ? User() : Anonymous());
        return name switch
        {
            "main" => Render<MainLayout>(p => p.AddCascadingValue(state).Add(l => l.Body, "x")).Markup,
            "admin" => Render<AdminLayout>(p => p.AddCascadingValue(State(User("a@example.com", "Admin"))).Add(l => l.Body, "x")).Markup,
            "bleed" => Render<BleedLayout>(p => p.AddCascadingValue(state).Add(l => l.Body, "x")).Markup,
            "home" => Render<HomeLayout>(p => p.AddCascadingValue(state).Add(l => l.Body, "x")).Markup,
            _ => Render<ListingLayout>(p => p.AddCascadingValue(state).Add(l => l.Body, "x")).Markup,
        };
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-6")]
    [InlineData("main", "class=\"top strip\"")]
    [InlineData("admin", "class=\"top strip\"")]
    [InlineData("bleed", "class=\"top strip wrap-wide\"")]
    [InlineData("home", "class=\"night night-home\"")]
    [InlineData("listing", "class=\"night night-wide\"")]
    public void EveryLayout_HasExactlyOneSetOfLayers_OneHeader_AndOneTopBlock(string layout, string expected)
    {
        var markup = LayoutMarkup(layout);

        foreach (var layer in _layerNames)
        {
            System.Text.RegularExpressions.Regex.Count(markup, $"class=\"{layer}\" aria-hidden=\"true\"").ShouldBe(1, layer);
        }

        System.Text.RegularExpressions.Regex.Count(markup, "<header class=\"site-header\"").ShouldBe(1);
        System.Text.RegularExpressions.Regex.Count(markup, "class=\"top[ \"]").ShouldBe(1);
        System.Text.RegularExpressions.Regex.Count(markup, "class=\"night[ \"]").ShouldBe(1);
        markup.ShouldContain(expected);
        markup.ShouldNotContain("style=");
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-6")]
    [InlineData("bleed")]
    [InlineData("home")]
    public void TheBanner_StandsAboveThePicture_InTheLayoutsThatPutThePageTopOnTheCity(string layout)
    {
        var markup = LayoutMarkup(layout, signedIn: true);

        var banner = markup.IndexOf("data-unverified-banner", StringComparison.Ordinal);
        banner.ShouldBeGreaterThan(-1);
        banner.ShouldBeLessThan(markup.IndexOf("night-sky", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void ATopSlot_StaysInPlaceWithoutALayout_AndGoesToTheTopBlockInsideOne()
    {
        Render<TopSlot>(p => p.AddChildContent("<h1>Title</h1>")).FindAll("h1").Count.ShouldBe(1);

        Microsoft.AspNetCore.Components.RenderFragment body = builder =>
        {
            builder.OpenComponent<TopSlot>(0);
            builder.AddAttribute(1, "ChildContent", (Microsoft.AspNetCore.Components.RenderFragment)(inner => inner.AddMarkupContent(0, "<h1 id=\"t\">Title</h1>")));
            builder.CloseComponent();
        };
        var inHome = Render<HomeLayout>(p => p.AddCascadingValue(State(Anonymous())).Add(l => l.Body, body));

        inHome.Find("div.night .top #t").ShouldNotBeNull();
        inHome.Find("main").QuerySelector("#t").ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void SiteCss_OneCity_LayersTransitionNamesReducedMotionAndTheMarigoldButton()
    {
        var css = Css();

        css.ShouldContain("url(\"../img/city-houses.svg\")");
        css.ShouldContain("url(\"../img/city-lamps.svg\")");
        css.ShouldContain("url(\"../img/city-lamps-home.svg\")");
        css.ShouldContain("url(\"../img/city-lamps-phone.svg\")");
        css.ShouldContain(".night-home {\n  --k: 2.2;");
        css.ShouldContain("@view-transition {\n  navigation: auto;");
        foreach (var name in new[] { "night-sky", "night-houses", "night-lamps", "site-header", "page-top", "home-top" })
        {
            css.ShouldContain($"view-transition-name: {name};");
        }

        css.ShouldContain("--anchor:");
        css.ShouldContain("animation-duration: .55s;");
        css.ShouldContain("@media (prefers-reduced-motion: reduce) {\n  @view-transition {\n    navigation: none;");
        var cta = css[css.IndexOf("  .night .nav-cta {", StringComparison.Ordinal)..];
        cta[..cta.IndexOf('}', StringComparison.Ordinal)].ShouldContain("background: var(--marigold);");
        css.ShouldNotContain("street");
        css.ShouldContain("html:has([data-wake-status])::view-transition-old(*)");
        css.ShouldContain("z-index: 40;");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void SiteCss_LightSurfacesInsideTheNightTop_SetTheirOwnTextColour_AndTheNightDoesNotForceWhite()
    {
        var css = Css();

        // .night must not hand white text to everything inside it: the white sign-in card and the other light surfaces would get white on white.
        Rule(css, ".night").ShouldNotContain("color:");
        Rule(css, ".auth-card").ShouldContain("color: var(--ink);");
        css.ShouldContain(".hero {\n  padding: var(--s7) 0 var(--s7);\n  color: var(--on-ink);");
        Rule(css, ".auth-side").ShouldContain("color: var(--on-ink);");
        Rule(css, ".night .brand,\n.night .menu > summary").ShouldContain("color: var(--on-ink);");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void SiteCss_TheSignInStage_RunsDownToTheFooter_WithoutAStripOfCork()
    {
        var css = Css();

        css.ShouldContain("body > .night:has(.auth-stage) {\n  flex: 1 0 auto;");
        css.ShouldContain("body > main.page-bleed:not(:has(*)) {\n  flex: 0 0 auto;\n  padding-bottom: 0;");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void SiteCss_TheLampsAndTheMenuStayStill_BetweenSmallPages()
    {
        var css = Css();

        // One horizontal origin of the city on every page, so it does not jump sideways between the catalogue and a listing.
        css.ShouldContain("--cx: max(0px, (100vw - 76rem) / 2);");
        css.ShouldNotContain("has(.night-wide)");
        // The menu row is the same width on every page.
        css.ShouldContain(".night .header-inner {\n  max-width: 92rem;");
        // The small lamps have no animation between two pages that both have them; Home's lamps have their own name.
        css.ShouldContain(".night-home .night-lamps {\n  view-transition-name: home-lamps;");
        css.ShouldContain("::view-transition-group(night-lamps),\n::view-transition-group(home-lamps) {\n  animation: none;");
        css.ShouldContain("::view-transition-old(night-lamps) {\n  display: none;");
        css.ShouldContain("::view-transition-new(night-lamps) {\n  animation: none;");
        css.ShouldContain("::view-transition-old(night-lamps):only-child,\n::view-transition-old(home-lamps) {\n  display: block;");
        // The header is not drawn twice and does not fade.
        css.ShouldContain("::view-transition-old(site-header) {\n  display: none;");
        css.ShouldContain("::view-transition-new(site-header) {\n  animation: none;");
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-6")]
    [InlineData("street.svg")]
    [InlineData("street-home.svg")]
    [InlineData("street-title.svg")]
    [InlineData("street-header.svg")]
    public void TheOldPictures_AreGone(string file) => File.Exists(Wwwroot("img", file)).ShouldBeFalse();

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void SiteCss_NightBlocks_HaveTheWhiteHeading_TheGlow_AndTheCentredControls()
    {
        var css = Css();

        Rule(css, ".nm-head h2").ShouldContain("color: var(--on-ink);");
        Rule(css, ".nm-head h2").ShouldNotContain("marigold");
        Rule(css, ".near-head h2").ShouldContain("color: var(--on-ink);");
        Rule(css, ".night-case").ShouldContain("radial-gradient(70rem 36rem at 50% -4rem, rgba(245, 184, 31, .52), transparent 76%), var(--sky-top)");
        var act = Rule(css, ".nm-act");
        act.ShouldContain("flex-direction: column;");
        act.ShouldContain("align-items: center;");
        act.ShouldContain("width: max-content;");
        act.ShouldContain("max-width: 100%;");
        Rule(css, ".nm-chips li").ShouldContain("border-radius: 99px;");
        Rule(css, ".nm-ring").ShouldContain("width: 104px;");
    }

    private static string Rule(string css, string selector)
    {
        var match = System.Text.RegularExpressions.Regex.Match(css, "^" + System.Text.RegularExpressions.Regex.Escape(selector) + @" \{\n(?<body>[^}]*)\}", System.Text.RegularExpressions.RegexOptions.Multiline);
        match.Success.ShouldBeTrue($"rule {selector} exists");
        return match.Groups["body"].Value;
    }

    [Fact]
    [Trait("AC", "FEAT-014/S1")]
    public void MainLayout_StaysTheSheet()
    {
        var cut = Render<MainLayout>(p => p.AddCascadingValue(State(Anonymous())).Add(l => l.Body, "<p>x</p>"));

        cut.Find("main").ClassList.ShouldBe(["page"]);
    }

    [Theory]
    [Trait("AC", "FEAT-014/S1")]
    [InlineData("fonts", "rubik-400.woff")]
    [InlineData("fonts", "rubik-700.woff")]
    [InlineData("fonts", "OFL.txt")]
    [InlineData("img", "board.svg")]
    [InlineData("img", "city-houses.svg")]
    [InlineData("img", "city-lamps.svg")]
    [InlineData("img", "city-lamps-home.svg")]
    [InlineData("img", "city-lamps-phone.svg")]
    [InlineData("img", "skyline.svg")]
    [InlineData("img", "icons.svg")]
    [InlineData("img", "pet-dog.svg")]
    [InlineData("img", "pet-cat.svg")]
    public void TheFontAndImageFiles_AreShippedWithTheSite(string folder, string file)
    {
        File.Exists(Wwwroot(folder, file)).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S1")]
    public void Favicon_IsAPlainSvgInTheLampPostColours_AndTheAppLinksIt()
    {
        var svg = File.ReadAllText(Wwwroot("img", "favicon.svg"));
        var app = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "App.razor"));

        svg.ShouldStartWith("<svg xmlns=\"http://www.w3.org/2000/svg\"");
        svg.ShouldContain("#201c17");
        svg.ShouldContain("#f5b81f");
        svg.ShouldNotContain("<script", Case.Insensitive);
        svg.ShouldNotContain("<style", Case.Insensitive);
        svg.ShouldNotContain("style=", Case.Insensitive);
        svg.Replace("http://www.w3.org/2000/svg", "", StringComparison.Ordinal).ShouldNotContain("http");
        app.ShouldContain("<link rel=\"icon\" type=\"image/svg+xml\" href=\"/@Assets[\"img/favicon.svg\"]\" />");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S1")]
    public void TheSheet_LoadsRubikFromThisOrigin_HasNoDarkModeAndKeepsHiddenWorking()
    {
        var css = Css();

        css.ShouldContain("url(\"../fonts/rubik-400.woff\")");
        css.ShouldContain("url(\"../fonts/rubik-700.woff\")");
        css.ShouldContain("[hidden] {\n  display: none !important;");
        css.ShouldNotContain("prefers-color-scheme");
        css.ShouldNotContain("@import");
        css.ShouldNotContain("http://fonts");
        css.ShouldNotContain("https://");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S1")]
    public void MapAttributionLink_UsesADesignTokenColourWithContrastOfAtLeast4Point5()
    {
        var css = Css();

        css.ShouldContain(".leaflet-container .leaflet-control-attribution a {\n  color: var(--focus);\n}");
        var focus = System.Text.RegularExpressions.Regex.Match(css, @"--focus:\s*#([0-9a-fA-F]{6});").Groups[1].Value;
        focus.ShouldNotBeNullOrEmpty();

        // Leaflet paints the panel white at 80 %: over the darkest tile that is #cccccc, over a light one nearly white.
        Contrast(focus, "cccccc").ShouldBeGreaterThanOrEqualTo(4.5);
        Contrast(focus, "ffffff").ShouldBeGreaterThanOrEqualTo(4.5);
    }

    private static double Contrast(string foreground, string background)
    {
        var a = Luminance(foreground);
        var b = Luminance(background);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(string hex)
    {
        double Channel(int start)
        {
            var c = Convert.ToInt32(hex.Substring(start, 2), 16) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(0)) + (0.7152 * Channel(2)) + (0.0722 * Channel(4));
    }

    [Fact]
    [Trait("AC", "FEAT-014/S1")]
    public void TheSheet_IsReadable_NotMinified()
    {
        var lines = Css().Split('\n');

        lines.Length.ShouldBeGreaterThan(500);
        lines.Max(line => line.Length).ShouldBeLessThan(700);
    }
}
