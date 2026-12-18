using System.Text.RegularExpressions;
using AIAnimalFind.Web.UnitTests.TestSupport;

namespace AIAnimalFind.Web.UnitTests.Security;

/// <summary>
/// FEAT-039: static rules for <c>listing-form.js</c>, the script of the poster. A same-origin module that stores nothing, sends nothing, builds no HTML and no style, takes every
/// text from the data- attributes the server wrote, and does nothing where there is no poster.
/// </summary>
public sealed partial class ListingFormScriptTests
{
    private static string Js(params string[] parts) => Path.Combine([SourceTree.WebProject, "wwwroot", "js", .. parts]);

    private static string Code() => File.ReadAllText(Js("listing-form.js"));

    private static string WithoutComments(string code) =>
        string.Join('\n', code.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    [GeneratedRegex(@"\bfetch\s*\(|\.style\b|setAttribute\s*\(\s*['""]style|cssText|createElement\s*\(\s*['""](script|style)|insertAdjacentElement")]
    private static partial Regex ForbiddenHere();

    [Fact]
    [Trait("AC", "FEAT-039/D7")]
    public void Script_StartsAtThePoster_AndDoesNothingElsewhere()
    {
        var code = Code();

        code.ShouldContain("document.querySelector('[data-kind]')");
        code.ShouldContain("if (!paper) {");
        code.ShouldContain("window.addEventListener('pageshow', update)");
    }

    [Fact]
    [Trait("AC", "FEAT-039/D7")]
    public void Script_MakesNoRequest_SetsNoStyle_AndShowsTextsWithTextContentFromDataAttributesOnly()
    {
        var code = WithoutComments(Code());

        ForbiddenHere().Matches(code).Select(m => m.Value).ShouldBeEmpty();
        code.ShouldContain("element.textContent = text;");
        code.ShouldContain("element.dataset[kind]");
        code.ShouldNotContain("innerText");
        code.ShouldNotContain("`<");
        code.ShouldNotContain("'<");
    }

    [Fact]
    [Trait("AC", "FEAT-039/D7")]
    public void Script_WritesNoFieldValue_ThatItDoesNotOwn()
    {
        Regex.Count(WithoutComments(Code()), @"\.value\s*=[^=]").ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-039/D7")]
    public void FormsScript_HasNoValueAtAll()
    {
        File.ReadAllText(Js("forms.js")).ShouldNotContain(".value");
    }

    [Fact]
    [Trait("AC", "FEAT-039/D7")]
    public void SyncFoundBlocks_IsDefinedOnce_InTheWholeScriptFolder()
    {
        var definitions = Directory.GetFiles(Js(), "*.js")
            .Where(file => Regex.IsMatch(File.ReadAllText(file), @"function\s+syncFoundBlocks\b"))
            .Select(Path.GetFileName)
            .ToList();

        definitions.ShouldBe(["listing-form.js"]);
        File.ReadAllText(Js("location-picker.js")).ShouldNotContain("syncFoundBlocks");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    [Trait("AC", "FEAT-008/US-4/S9")]
    public void FoundOnlyQuestions_FollowTheTypeRadio_AndTheNameFieldFollowsThePills_AndTouchNothingElse()
    {
        var code = Code();

        code.ShouldContain("[data-found-only]");
        code.ShouldContain("foundBlock.hidden = chosenType() === 'Lost'");
        code.ShouldContain("[data-where-now-name]");
        code.ShouldContain("NAMED_PLACES = ['Shelter', 'VetClinic']");
        code.ShouldContain("nameBlock.hidden = !(chosen && NAMED_PLACES.includes(chosen.value))");
        code.ShouldContain("radio.addEventListener('change', syncFoundBlocks)");
        code.ShouldContain("input[type=\"radio\"][name=\"${TYPE_FIELD}\"]");
        code.ShouldContain("radio.addEventListener('change', update)");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-1")]
    public void TheScript_IsLoadedAfterThePhotoScript_AndOnlyOnTheTwoFormPages()
    {
        var app = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "App.razor"));

        var photos = app.IndexOf("js/listing-photos.js", StringComparison.Ordinal);
        var form = app.IndexOf("js/listing-form.js", StringComparison.Ordinal);
        photos.ShouldBeGreaterThan(-1);
        form.ShouldBeGreaterThan(photos);
        app.Substring(photos, form - photos).ShouldContain("@if (IsFormPage)");
        app.ShouldContain("ListingPaths.IsForm(HttpContext.Request.Path)");
    }
}
