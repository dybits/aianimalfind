using AIAnimalFind.Web.Components.Layout;
using AIAnimalFind.Web.Components.Listings;
using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Http;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-039 T1: the poster layout (one set of layers, main inside the top block), the poster itself and its style rules.</summary>
public sealed class PosterLayoutTests : WebTestContext
{
    private static string Css() => File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css")).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>The rules of this feature: from its first comment to the next feature's comment.</summary>
    private static string PosterCss()
    {
        var css = Css();
        var start = css.IndexOf("/* FEAT-039: the listing form is a poster", StringComparison.Ordinal);
        start.ShouldBeGreaterThan(-1);
        var end = css.IndexOf("/* FEAT-036:", start, StringComparison.Ordinal);
        end.ShouldBeGreaterThan(start);
        return css[start..end];
    }

    private IRenderedComponent<PosterLayout> RenderLayout() =>
        Render<PosterLayout>(p => p.AddCascadingValue(State(Anonymous())).Add(l => l.Body, "<p id=\"body\">x</p>"));

    [Fact]
    [Trait("AC", "FEAT-039/US-1")]
    public void Layout_HasOneSetOfLayers_OneHeader_AndTheMainInsideTheTopBlock()
    {
        var cut = RenderLayout();

        foreach (var layer in new[] { "night-sky", "night-houses", "night-lamps" })
        {
            cut.FindAll($"div.night.night-post > div.{layer}[aria-hidden=true]").Count.ShouldBe(1, layer);
        }

        cut.FindAll("div.night > header.site-header").Count.ShouldBe(1);
        var main = cut.Find("div.night > div.top > main#main.lp-main");
        main.GetAttribute("tabindex").ShouldBe("-1");
        main.QuerySelector("#body").ShouldNotBeNull();
        cut.FindAll("main").Count.ShouldBe(1);
        cut.Find("a.skip-link").GetAttribute("href").ShouldBe("#main");
        cut.FindAll("footer.site-footer").Count.ShouldBe(1);
        cut.Markup.ShouldNotContain("style=");
        cut.Markup.ShouldNotContain("night-home");
    }

    [Theory]
    [Trait("AC", "FEAT-039/US-1")]
    [InlineData("Lost", "lost")]
    [InlineData("Found", "found")]
    [InlineData(null, "none")]
    [InlineData("Other", "none")]
    public void Poster_TheKindFollowsTheType(string? type, string kind)
    {
        Poster.KindOf(type).ShouldBe(kind);
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-1")]
    public void Poster_HasOneH1_TheWordIsHiddenFromReaders_AndTheHeadingIsReadAloud()
    {
        var cut = Render<Poster>(p => p.Add(x => x.Kind, Poster.Lost).Add(x => x.Word, "LOST").Add(x => x.Heading, "I lost a pet").AddChildContent("<p id=\"inside\">x</p>"));

        cut.FindAll("h1").Count.ShouldBe(1);
        cut.Find("h1 .lp-word").GetAttribute("aria-hidden").ShouldBe("true");
        cut.Find("h1 .lp-word").TextContent.ShouldBe("LOST");
        cut.Find("h1 .visually-hidden").TextContent.ShouldBe("I lost a pet");
        cut.Find("div.lp-paper").GetAttribute("data-kind").ShouldBe("lost");
        cut.Find("div.lp-paper .lp-body #inside").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-1")]
    public void Poster_LampPoleNailsAndTheStrip_AreDecorationWithoutStyleOrText()
    {
        var cut = Render<Poster>(p => p.Add(x => x.Word, "New listing").Add(x => x.Heading, "New listing"));

        foreach (var selector in new[] { "svg.lp-lamp", "svg.lp-pole", "span.lp-nail-l", "span.lp-nail-r", "div.lp-tear" })
        {
            cut.Find(selector).GetAttribute("aria-hidden").ShouldBe("true", selector);
        }

        cut.Find("svg.lp-lamp").TextContent.ShouldBeEmpty();
        cut.Find("div.lp-tear").TextContent.ShouldBeEmpty();
        cut.Markup.ShouldNotContain("style=");
        cut.Find("div.lp-paper").GetAttribute("data-kind").ShouldBe("none");
        cut.FindAll("[data-kind-text]").ShouldBeEmpty("a page that does not switch writes no second text");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-1")]
    public void Poster_Switchable_CarriesBothTextsNextToTheCurrentOne()
    {
        var cut = Render<Poster>(p => p.Add(x => x.Kind, Poster.Found).Add(x => x.Word, "FOUND").Add(x => x.Heading, "I found a pet").Add(x => x.Switchable, true));

        var word = cut.Find(".lp-word [data-kind-text]");
        word.GetAttribute("data-lost").ShouldBe("LOST");
        word.GetAttribute("data-found").ShouldBe("FOUND");
        word.TextContent.ShouldBe("FOUND");
        var heading = cut.Find("h1 > .visually-hidden[data-kind-text]");
        heading.GetAttribute("data-lost").ShouldBe("I lost a pet");
        heading.GetAttribute("data-found").ShouldBe("I found a pet");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-1")]
    public void Poster_HostileTextIsEncoded()
    {
        var cut = Render<Poster>(p => p.Add(x => x.Word, "<img src=x onerror=alert(1)>").Add(x => x.Heading, "<script>alert(1)</script>"));

        cut.Markup.ShouldNotContain("<img");
        cut.Markup.ShouldNotContain("<script");
        cut.Find("h1 .lp-word").TextContent.ShouldBe("<img src=x onerror=alert(1)>");
    }

    [Fact]
    [Trait("AC", "FEAT-039/D2")]
    public void TheStyles_KeepOnlyTheHeaderTransitionName_AndUseNoUrlImportOrImportant()
    {
        var css = PosterCss();

        css.ShouldNotContain("view-transition-name: night");
        css.ShouldNotContain("view-transition-name: page-top");
        css.ShouldNotContain("view-transition-name: home");
        css.ShouldContain(".night-post .night-sky,");
        css.ShouldContain("view-transition-name: none;");
        css.ShouldContain("::view-transition-new(night-sky):only-child {\n  animation: none;");
        css.ShouldNotContain("url(");
        css.ShouldNotContain("@import");
        System.Text.RegularExpressions.Regex.Count(css, "!important").ShouldBe(1, "one forced rule: it shows the found-only block over [hidden] when the radio says Found and there is no script");
        css.ShouldContain("isolation: isolate;");
        css.ShouldContain("max(45%, calc(100% - 640px))");
    }

    [Theory]
    [Trait("AC", "FEAT-039/US-1")]
    [InlineData("/listings/new", true)]
    [InlineData("/Listings/New", true)]
    [InlineData("/listings/new/", false)]
    [InlineData("/listings/new/x", false)]
    [InlineData("/listings/newer", false)]
    [InlineData("/listings", false)]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/edit", true)]
    [InlineData("/LISTINGS/5F0C2B7E-3A41-4D6F-9C1E-2B8A7D4E6F10/EDIT", true)]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/edit/", false)]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/edit/more", false)]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10", false)]
    [InlineData("/listings/not-a-guid/edit", false)]
    [InlineData("/x/listings/new", false)]
    public void IsForm_IsTheTwoExactPathsOnly(string path, bool expected)
    {
        ListingPaths.IsForm(new PathString(path)).ShouldBe(expected);
        ListingPaths.IsForm(default).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-039/NFR-Cleanup")]
    public void TheOldFormRulesAndTexts_AreGoneFromTheWholeWebProject()
    {
        string[] gone = [".type-change", ".form-step", "step-title", "PostingLost", "PostingFound", "type-change", "form-step"];
        var files = Directory.EnumerateFiles(SourceTree.WebProject, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".razor", StringComparison.Ordinal) || path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".css", StringComparison.Ordinal) || path.EndsWith(".js", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}lib{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            foreach (var name in gone)
            {
                text.ShouldNotContain(name, Case.Sensitive, $"{file}: {name}");
            }
        }

        // What stays: the rules other pages and the no-script state still use.
        var css = Css();
        foreach (var kept in new[] { ".field-check {", ".photo-previews {", ".photo-status", ".more-details {", ".disclosure-body {", ".coords {", ".place-search {", ".suggestions {", ".location-map {", ".field input[type=file] {" })
        {
            css.ShouldContain(kept);
        }

        css.ShouldContain("/* The poster uses them (FEAT-039)");
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "Auth", "UiText.cs")).ShouldContain("PickerLegend");
    }

    [Fact]
    [Trait("AC", "FEAT-039/NFR-Print")]
    public void Print_HidesTheSceneAndTheNote_AndForcedColoursShowTheChoiceByBordersAndTheCheckMark()
    {
        var css = PosterCss();

        var print = css[css.IndexOf("@media print {", StringComparison.Ordinal)..css.IndexOf("/* Forced colours", StringComparison.Ordinal)];
        foreach (var name in new[] { ".night-sky", ".night-houses", ".night-lamps", ".site-header", ".site-footer", ".lp-lamp", ".lp-pole", ".lp-nail", ".lp-tear", ".lp-note" })
        {
            print.ShouldContain(name);
        }

        print.ShouldContain("display: none;");
        print.ShouldContain("background: #fff;");
        print.ShouldContain("color: #000;");

        var forced = css[css.IndexOf("@media (forced-colors: active) {", StringComparison.Ordinal)..];
        forced.ShouldContain(".lp-choice input:checked + .lp-face");
        forced.ShouldContain(".lp-pill input:checked + .lp-face");
        forced.ShouldContain(".lp-tile input:checked + .lp-face");
        forced.ShouldContain("border: 4px solid Highlight;");
        forced.ShouldContain(".lp-tile .lp-tick");
        forced.ShouldContain(".lp-box");
        forced.ShouldNotContain("background");
    }

    [Fact]
    [Trait("AC", "FEAT-039/NFR-Layout")]
    public void TheNote_HangsBesideThePaperFrom90rem_AndSticksOnlyWhenTheWindowIsAlsoHigh()
    {
        var css = PosterCss();

        css.ShouldContain("@media (min-width: 90rem) {\n  .lp-note {\n    position: absolute;");
        css.ShouldContain("width: 13.25rem;");
        css.ShouldContain("left: calc(100% + 20px);");
        css.ShouldContain("@media (min-width: 90rem) and (min-height: 44rem) {\n  .lp-note-card {\n    position: sticky;");
        System.Text.RegularExpressions.Regex.Count(css, "position: sticky;").ShouldBe(1);
        // Columns of different height start at the top; nothing is stretched or centred.
        css.ShouldNotContain("align-items: stretch");
        css.ShouldNotContain("align-items: center;\n  gap: 0 30px");
    }
}
