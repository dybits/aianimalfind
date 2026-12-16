using System.Text.RegularExpressions;
using AIAnimalFind.Web.UnitTests.TestSupport;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014, QA round: the rules of <c>auth-dog.js</c> read as text, the hooks the site scripts rely on, and no new request to a third party.</summary>
public sealed partial class QaScriptsAndHooksGapTests
{
    private static string Wwwroot(params string[] parts) => Path.Combine([SourceTree.WebProject, "wwwroot", .. parts]);

    private static string DogScript()
    {
        var text = File.ReadAllText(Wwwroot("js", "auth-dog.js"));
        return string.Join('\n', text.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
    }

    [GeneratedRegex(@"addEventListener\(\s*'([^']+)'")]
    private static partial Regex Listener();

    [GeneratedRegex(@"\.type\b|getAttribute\('(type|value)'\)|\bvalue\b|selection|\.textContent|\.innerText|\.outerHTML|\.src\b|\.href\b|navigator\.|\blocation\b|postMessage|new Image|document\.write|Function\(|import\(|\.focus\(|\.blur\(|\.click\(|\.dispatchEvent|\.submit\(|\.reset\(")]
    private static partial Regex Forbidden();

    [GeneratedRegex(@"data-([a-z][a-z-]*)")]
    private static partial Regex AnyHook();

    // ---- auth-dog.js

    [Fact]
    [Trait("AC", "FEAT-014/S9b")]
    public void Script_ListensOnlyToFocusPointerAndPageEvents_AndChangeOnTheMotionQuery()
    {
        var names = Listener().Matches(DogScript()).Select(m => m.Groups[1].Value).Order().ToList();

        names.ShouldBe(["change", "focusin", "focusout", "pagehide", "pageshow", "pointermove"]);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9b")]
    public void Script_DoesNothingThatCouldReadOrChangeAField()
    {
        // No `value`, no `type` read or write, no selection, no text read, no programmatic focus, click or submit.
        Forbidden().Matches(DogScript()).Select(m => m.Value).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9b")]
    public void Script_WritesOnlyTheDogState_AndTheEyeTransforms()
    {
        var script = DogScript();

        Regex.Matches(script, @"setAttribute\('([^']+)'").Select(m => m.Groups[1].Value).Distinct().Order().ShouldBe(["transform"]);
        Regex.Matches(script, @"\.dataset\.(\w+)\s*=").Select(m => m.Groups[1].Value).Distinct().ShouldBe(["dogState"]);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9b")]
    public void Script_UsesOnlyPasswordHooksOfPasswordInputAndTheDogHooks()
    {
        var hooks = AnyHook().Matches(DogScript()).Select(m => m.Value).Distinct().Order().ToList();

        hooks.ShouldBe(["data-dog", "data-dog-eye", "data-dog-glint", "data-password-input", "data-password-toggle"]);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9b")]
    public void Script_EarsAnd_Eyes_FollowTheDecisions()
    {
        var script = DogScript();
        var css = File.ReadAllText(Wwwroot("css", "site.css")).ReplaceLineEndings("\n");

        // Decision 2026-11-03: 520 ms ease-in-out, the right ear 40 ms later, no bounce (no control point beyond 0..1 vertically).
        css.ShouldContain("transition: transform 520ms cubic-bezier(.45, .05, .25, 1);");
        css.ShouldContain(".dog-ear-right {\n  transition-delay: 40ms;");
        Regex.Matches(css, @"\.dog-ear-left\s*\{[^}]*transition-delay").ShouldBeEmpty();
        var bezier = Regex.Match(css, @"cubic-bezier\(([^)]*)\)\s*;\s*\}\s*\.dog-ear-right").Groups[1].Value;
        bezier.ShouldNotBeNullOrEmpty();
        var numbers = bezier.Split(',').Select(n => double.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        numbers.ShouldAllBe(n => n >= 0 && n <= 1);

        // In the peek state the open eye keeps following the pointer: only the covered state stops the follow.
        script.ShouldContain("if (mode !== 'covered' && pointer)");
        script.ShouldContain("const GLINT_REACH = 6;");
        script.ShouldContain("const AHEAD = 'translate(2 -2.5)';");
    }

    // ---- hooks

    [Fact]
    [Trait("AC", "FEAT-014/NFR-Hooks")]
    public void EveryHookTheSiteScriptsLookFor_StillExistsInTheMarkupSources()
    {
        var markup = string.Concat(Directory.EnumerateFiles(SourceTree.WebProject, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".razor", StringComparison.Ordinal) || path.EndsWith(".cs", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(File.ReadAllText));

        var missing = new List<string>();
        foreach (var script in Directory.EnumerateFiles(Wwwroot("js"), "*.js"))
        {
            var hooks = AnyHook().Matches(File.ReadAllText(script)).Select(m => "data-" + m.Groups[1].Value).Distinct();
            missing.AddRange(hooks.Where(hook => !markup.Contains(hook, StringComparison.Ordinal)).Select(hook => $"{Path.GetFileName(script)}: {hook}"));
        }

        missing.ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-014/NFR-Hooks")]
    [InlineData("Components/Account/PasswordInput.razor", "data-password-input")]
    [InlineData("Components/Account/PasswordInput.razor", "data-password-toggle")]
    [InlineData("Components/Account/SubmitButton.razor", "data-wait-text")]
    [InlineData("Components/Account/SubmitButton.razor", "data-wait-label")]
    [InlineData("Components/Account/SubmitButton.razor", "data-submit-status")]
    [InlineData("Components/Listings/LocationPicker.razor", "data-location-picker")]
    [InlineData("Components/Listings/LocationPicker.razor", "data-place-query")]
    [InlineData("Components/Listings/LocationPicker.razor", "data-coords")]
    [InlineData("Components/Listings/PhotoPicker.razor", "data-photos-input")]
    [InlineData("Components/Listings/PhotoPicker.razor", "data-photos-messages")]
    public void TheHooksOfTheSharedComponents_AreStillThere(string file, string hook)
    {
        File.ReadAllText(Path.Combine(SourceTree.WebProject, file.Replace('/', Path.DirectorySeparatorChar))).ShouldContain(hook);
    }

    // ---- no new request to a third party

    [Fact]
    [Trait("AC", "FEAT-014/NFR-NoThirdParty")]
    public void TheSheet_LoadsNothingFromAnotherOrigin()
    {
        var css = File.ReadAllText(Wwwroot("css", "site.css"));

        css.ShouldNotContain("@import");
        foreach (Match url in Regex.Matches(css, @"url\(\s*(?<q>[""']?)(?<target>[^)""']+)\k<q>\s*\)"))
        {
            var target = url.Groups["target"].Value;
            (target.StartsWith("../", StringComparison.Ordinal) || target.StartsWith("data:image/svg+xml,", StringComparison.Ordinal))
                .ShouldBeTrue($"url({target}) must be a file of this site or an inline SVG");
        }

        // Inside an inline SVG the only address is the XML namespace, which is never fetched.
        Regex.Matches(css, @"https?://[^\s'""%)]+").Select(m => m.Value).Distinct().ShouldBe(["http://www.w3.org/2000/svg"]);
    }

    [Fact]
    [Trait("AC", "FEAT-014/NFR-NoThirdParty")]
    public void TheNewImages_AreSelfContained_AndReferenceNothingOutside()
    {
        foreach (var svg in Directory.EnumerateFiles(Wwwroot("img"), "*.svg"))
        {
            var text = File.ReadAllText(svg);
            Regex.Matches(text, @"(href|src)\s*=\s*""(?!#)[^""]*""").ShouldBeEmpty(Path.GetFileName(svg));
            text.ShouldNotContain("@import");
            Regex.Matches(text, @"url\(\s*['""]?(?!#)").ShouldBeEmpty(Path.GetFileName(svg));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-014/NFR-NoThirdParty")]
    public void TheComponents_PointAtNoOtherOriginThanTheKnownMapAttributionLink()
    {
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(SourceTree.WebProject, "Components"), "*.razor", SearchOption.AllDirectories))
        {
            foreach (Match match in Regex.Matches(File.ReadAllText(file), @"(src|href|srcset|action|poster|data)\s*=\s*""https?://[^""]+"""))
            {
                found.Add($"{Path.GetFileName(file)}: {match.Value}");
            }
        }

        // The attribution link of the map existed before this feature and is a link the person follows, not a request the page makes.
        found.ShouldAllBe(entry => entry.Contains("https://www.openstreetmap.org/copyright", StringComparison.Ordinal));
        Regex.Matches(File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "App.razor")), @"https?://").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/NFR-NoThirdParty")]
    public void TheFonts_AreFilesOfThisSite()
    {
        File.Exists(Wwwroot("fonts", "rubik-400.woff")).ShouldBeTrue();
        File.Exists(Wwwroot("fonts", "rubik-latin-600-normal.woff2")).ShouldBeTrue();
        File.Exists(Wwwroot("fonts", "rubik-latin-ext-600-normal.woff2")).ShouldBeTrue();
        File.Exists(Wwwroot("fonts", "rubik-cyrillic-600-normal.woff2")).ShouldBeTrue();
        File.ReadAllText(Wwwroot("css", "site.css")).ShouldNotContain("fonts.googleapis");
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "App.razor")).ShouldNotContain("fonts.g");
    }

    // ---- decisions of 2026-11-03 that say "no"

    [Fact]
    [Trait("AC", "FEAT-014/S10")]
    public void Decisions_NoNextStepLink_NoForgotPassword_NoDarkMode_NoMapOnDetails()
    {
        var components = Directory.EnumerateFiles(Path.Combine(SourceTree.WebProject, "Components"), "*.razor", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(SourceTree.WebProject, f), File.ReadAllText);
        var ui = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Auth", "UiText.cs"));
        var all = string.Concat(components.Values) + ui;

        all.ShouldNotContain("Continue to the listing", Case.Insensitive);
        all.ShouldNotContain("Forgot password", Case.Insensitive);
        all.ShouldNotContain("Forgot your password", Case.Insensitive);
        File.ReadAllText(Wwwroot("css", "site.css")).ShouldNotContain("prefers-color-scheme");

        // The details page loads no map: no picker component, no map script or style, no coordinate formatting.
        var details = components[Path.Combine("Components", "Pages", "Listings", "ListingDetails.razor")];
        details.ShouldNotContain("LocationPicker");
        details.ShouldNotContain("leaflet", Case.Insensitive);
        details.ShouldNotContain("data-map");
    }
}
