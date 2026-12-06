using System.Text.RegularExpressions;
using AIAnimalFind.Web.UnitTests.TestSupport;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-031: the style sheet rules of the reason icons and the match card rhythm, and the footer skyline (visual checks are manual).</summary>
public sealed class MatchCardStylesTests
{
    private static string Wwwroot(params string[] parts) => Path.Combine([SourceTree.WebProject, "wwwroot", .. parts]);

    private static string Css() => File.ReadAllText(Wwwroot("css", "site.css")).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Rule(string css, string selector)
    {
        var match = Regex.Match(css, "^" + Regex.Escape(selector) + @" \{\n(?<body>[^}]*)\}", RegexOptions.Multiline);
        match.Success.ShouldBeTrue($"rule {selector} exists");
        return match.Groups["body"].Value;
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-3/S5")]
    public void SiteCss_HasNoGeneratedContentGlyphForReasons()
    {
        var css = Css();

        css.ShouldNotContain(".reasons li::before");
        Regex.IsMatch(css, @"\.reasons[^{]*::(before|after)").ShouldBeFalse();
        css.ShouldNotContain("�");
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-3/S1")]
    public void SiteCss_ReasonIcons_AreAlignedWithTheTextAndFollowTheTextColour()
    {
        var css = Css();

        Rule(css, ".match-reasons li").ShouldContain("display: inline-flex");
        Rule(css, ".reason-icon").ShouldContain("width: 1em");
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-4/S1")]
    public void SiteCss_MatchActions_StackWithTheTwelvePixelToken_AndNeverClipTheFocusRing()
    {
        var css = Css();

        var actions = Rule(css, ".match-actions");
        actions.ShouldContain("flex-direction: column");
        actions.ShouldContain("gap: var(--s3)");
        css.ShouldContain("--s3: 12px");
        Rule(css, ".match-confirm > form").ShouldContain("gap: var(--s3)");
        css.ShouldContain(".match-confirm");
        actions.ShouldNotContain("overflow");
        Rule(css, ".notice a.add-photo").ShouldContain("min-height: 44px");
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-2/S1")]
    public void Skyline_ClosesOnTheAbsoluteRightEdge_AndStaysStretchedOverTheFooter()
    {
        var svg = File.ReadAllText(Wwwroot("img", "skyline.svg"));

        svg.ShouldContain("H1440V520z");
        svg.ShouldContain("viewBox=\"0 390 1440 130\"");
        svg.ShouldContain("preserveAspectRatio=\"none\"");
    }
}
