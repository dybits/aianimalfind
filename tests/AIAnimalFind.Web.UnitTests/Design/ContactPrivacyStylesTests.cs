using System.Text.RegularExpressions;
using AIAnimalFind.Web.UnitTests.TestSupport;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-037: the new rules of the contact and Privacy pages in site.css (prefixes cr- and pv-), pinned as text because no browser runs in unit tests.</summary>
public sealed partial class ContactPrivacyStylesTests
{
    private static string Css() => File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css")).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string FeatureCss()
    {
        var css = Css();
        return Comment().Replace(css[css.IndexOf("/* FEAT-037: the contact request list as letters.", StringComparison.Ordinal)..], string.Empty);
    }

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"(?<selector>[^{}]+)\{(?<body>[^{}]*)\}")]
    private static partial Regex Rule();

    private static string BodyOf(string selector) =>
        Rule().Matches(FeatureCss()).Where(m => m.Groups["selector"].Value.Trim() == selector).Select(m => m.Groups["body"].Value).First();

    [Fact]
    [Trait("AC", "FEAT-037/US-1")]
    public void Stamp_HasTheShadowOnTheWrapper_AndTheMaskOnTheInnerPaper_WithTheOldChromiumPrefix()
    {
        BodyOf(".cr-stamp").ShouldContain("filter: drop-shadow(");
        BodyOf(".cr-stamp").ShouldNotContain("mask");
        var paper = BodyOf(".cr-stamp-paper");
        paper.ShouldContain("mask:");
        paper.Contains("-webkit-mask", StringComparison.Ordinal).ShouldBeFalse("the prefixed shorthand does not know exclude; without the standard mask the stamp stays a plain rectangle");
        paper.ShouldContain("linear-gradient(#000 0 0) exclude,");
        Regex.Count(paper, @"radial-gradient\(circle at (0|100%) (0|100%), #000 2\.8px, transparent 3\.2px\) 0 0 / 10px 10px round").ShouldBe(4);
        paper.ShouldNotContain("filter");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-1")]
    public void Letters_UseTheAgreedGrid_StripedEdge_AndTheStampSizes()
    {
        FeatureCss().ShouldContain("grid-template-columns: repeat(auto-fill, minmax(min(100%, 30rem), 1fr));");
        BodyOf(".cr-letter::after").ShouldContain("repeating-linear-gradient(");
        BodyOf(".cr-letter").ShouldContain("grid-template-columns: minmax(0, 1fr) 96px;");
        FeatureCss().ShouldContain("grid-template-columns: minmax(0, 1fr) 124px;");
        BodyOf(".cr-title").ShouldContain("min-height: 44px;");
        BodyOf(".cr-postmark").ShouldContain("pointer-events: none;");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-1")]
    public void Stamp_PerforationTilesRoundSoAllFourEdgesAreSymmetrical_AndAnEmptyStampIsCentred()
    {
        BodyOf(".cr-stamp-paper .no-photo").ShouldNotContain("display: block");
        BodyOf(".cr-text").ShouldContain("align-self: stretch;");
        BodyOf(".cr-gone .card-photo").ShouldContain("border-radius: var(--r-lg) var(--r-lg) 0 0;");
        FeatureCss().ShouldContain("align-items: start;");
        BodyOf(".cr-pair .cr-paw").ShouldContain("align-self: center;");
        var from48 = FeatureCss();
        from48 = from48[from48.IndexOf("@media (min-width: 48em)", StringComparison.Ordinal)..];
        from48.IndexOf(".cr-pair .cr-paw", StringComparison.Ordinal).ShouldBeLessThan(from48.IndexOf("@media (min-width: 60em)", StringComparison.Ordinal), "the paw is centred from 48em, where the pair becomes two columns");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-2")]
    public void RequestPage_UsesTheAgreedPairWidths_AndTheDecisionBlockScrollsBelowTheHeader()
    {
        FeatureCss().ShouldContain("grid-template-columns: minmax(0, 1fr) 72px minmax(0, 1fr);");
        FeatureCss().ShouldContain("grid-template-columns: 17rem 72px minmax(0, 1fr);");
        FeatureCss().ShouldContain("minmax(min(100%, 15rem), 1fr)");
        BodyOf(".cr-pair-solo").ShouldContain("max-width: 26rem;");
        BodyOf(".cr-decision").ShouldContain("scroll-margin-top:");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-3")]
    public void Privacy_FactsGoFromOneToTwoToFourColumns_AndTheIdTargetKeepsTheTitleInView()
    {
        var css = FeatureCss();
        css.ShouldContain("@media (min-width: 36em) {\n  .pv-facts {\n    grid-template-columns: repeat(2, minmax(0, 1fr));");
        css.ShouldContain("@media (min-width: 60em) {\n  .pv-facts {\n    grid-template-columns: repeat(4, minmax(0, 1fr));");
        BodyOf(".pv-text").ShouldContain("scroll-margin-top: 6rem;");
        BodyOf(".pv-section summary").ShouldContain("min-height: 62px;");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-3")]
    public void Print_OpensEverySection_HidesTheCityHeaderAndFooter_AndScopesItselfToThePrivacyPage()
    {
        var css = FeatureCss();
        var print = css[css.IndexOf("@media print", StringComparison.Ordinal)..];

        print.ShouldContain("body:has(.pv-page) details::details-content {\n    content-visibility: visible;\n    block-size: auto;");
        print.ShouldContain("body:has(.pv-page) .night,");
        print.ShouldContain("body:has(.pv-page) .site-header,");
        print.ShouldContain("body:has(.pv-page) .site-footer,");
        print.ShouldContain("border: 1px solid #000;");
        print.ShouldContain("color: #000;");
    }

    [Fact]
    [Trait("AC", "FEAT-037/NFR-Design")]
    public void NewRules_AddNoViewTransitionNameInlineStyleOrImport()
    {
        var css = FeatureCss();

        css.ShouldNotContain("view-transition-name");
        css.ShouldNotContain("@import");
        css.ShouldNotContain("url(");
        Css().ShouldContain("also used by the contact request and Privacy pages (FEAT-037)");
    }
}
