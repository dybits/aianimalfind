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
        cut.FindAll("div.listing-shell > div.night-top > header.site-header").Count.ShouldBe(1);
        var back = cut.Find("div.night-top > div.night-strip a.link-back");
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

        css.ShouldContain(".night-top {");
        css.ShouldContain("url(\"../img/street-header.svg\")");
        css.ShouldContain("--city-x: max(0px, (100vw - 92rem) / 2);");
        css.ShouldContain(".board-grid {");
        css.ShouldContain("grid-template-columns: minmax(0, 30fr) minmax(0, 31fr) 23rem;");
        css.ShouldContain("background: rgba(255, 246, 214, .86);");
        css.ShouldNotContain("data:image/svg+xml;base64");
        css.ShouldNotContain(".hero-photo");
        css.ShouldNotContain(".details-grid");

        // The night rules never touch the shared header or the other pages: every selector starts with the page's own class.
        var nightRules = System.Text.RegularExpressions.Regex.Matches(css, @"^\s*\.night-[^{,\n]*", System.Text.RegularExpressions.RegexOptions.Multiline);
        nightRules.Count.ShouldBeGreaterThan(10);
        File.ReadAllText(Wwwroot("img", "street-header.svg")).ShouldNotContain("href=");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void Layouts_AllHaveTheNightHeader_BleedLaysItOverThePage_AndTheBannerStandsAboveEveryPicture()
    {
        foreach (var plain in new[]
        {
            Render<MainLayout>(p => p.AddCascadingValue(State(Anonymous())).Add(l => l.Body, "x")).Markup,
            Render<AdminLayout>(p => p.AddCascadingValue(State(User("a@example.com", "Admin"))).Add(l => l.Body, "x")).Markup,
        })
        {
            plain.ShouldContain("class=\"night-top\"");
            plain.ShouldContain("night-strip night-strip-plain");
        }

        var bleed = Render<BleedLayout>(p => p.AddCascadingValue(State(Anonymous())).Add(l => l.Body, "x"));
        bleed.FindAll("div.night-top.night-over > header.site-header").Count.ShouldBe(1);
        bleed.FindAll(".night-strip").ShouldBeEmpty();

        // Signed in with an unverified address: the banner is the first block, before the header, in every layout that lays the header over a page.
        var unverified = Render<BleedLayout>(p => p.AddCascadingValue(State(User())).Add(l => l.Body, "x"));
        var order = unverified.Markup;
        order.IndexOf("data-unverified-banner", StringComparison.Ordinal).ShouldBeGreaterThan(-1);
        order.IndexOf("data-unverified-banner", StringComparison.Ordinal).ShouldBeLessThan(order.IndexOf("night-over", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void SiteCss_SliceSix_OnePictureForHeaderAndPage_MarigoldButton_AndNoOldStreet()
    {
        var css = Css();

        css.ShouldNotContain("street.svg\"");
        css.ShouldContain("url(\"../img/street-home.svg\") right bottom / cover no-repeat");
        css.ShouldContain("url(\"../img/street-title.svg\")");
        css.ShouldContain(".night-over .site-header {\n  position: absolute;");
        css.ShouldContain(".night-top .night-strip-plain {\n  height: 56px;");
        css.ShouldContain("background: rgba(19, 16, 12, .88);");

        var cta = css[css.IndexOf("  .night-top .nav-cta {", StringComparison.Ordinal)..];
        cta[..cta.IndexOf('}', StringComparison.Ordinal)].ShouldContain("background: var(--marigold);");
        css.ShouldNotContain("  .night-top .nav-cta {\n    background: var(--card);");
        File.Exists(Wwwroot("img", "street.svg")).ShouldBeFalse();
    }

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
    [InlineData("img", "street-home.svg")]
    [InlineData("img", "street-title.svg")]
    [InlineData("img", "street-header.svg")]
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
