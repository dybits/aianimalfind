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

        code.ShouldContain("document.querySelector('.lp-paper[data-kind]')");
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
    public void Script_WritesAFieldValue_OnlyOnTheTwoRadiusFieldsItOwns()
    {
        var owners = Regex.Matches(WithoutComments(Code()), @"(\w+)\.value\s*=[^=]").Select(m => m.Groups[1].Value).Distinct().Order().ToList();

        owners.ShouldBe(["number", "slider"]);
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

    [Fact]
    [Trait("AC", "FEAT-039/US-4")]
    public void RadiusSlider_HasTwentyEightSteps_WritesTheNumber_AndNeverChangesATypedNumber()
    {
        var code = Code();

        code.ShouldContain("[[50, 500, 50], [600, 1000, 100], [1500, 5000, 500], [6000, 10000, 1000]]");
        code.ShouldContain("slider.max = String(RADIUS_STEPS.length - 1);");
        code.ShouldContain("slider.hidden = false;");
        code.ShouldContain("number.dispatchEvent(new Event('input', { bubbles: true }));");
        code.ShouldContain("`${RADIUS_STEPS[index]} m`");
        // The number is written in one place only (the slider moved), and the typed-number path (follow) moves the slider alone.
        var follow = code[code.IndexOf("const follow = () => {", StringComparison.Ordinal)..code.IndexOf("slider.addEventListener('input'", StringComparison.Ordinal)];
        follow.ShouldNotContain("number.value =");
        Regex.Count(WithoutComments(code), @"number\.value\s*=[^=]").ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-4")]
    public void PlaceScript_SignalsAPlaceChange_AndSendsNoNewChangeEventForTheCoordinates()
    {
        var code = File.ReadAllText(Js("location-picker.js"));

        code.ShouldContain("new CustomEvent('place-changed', { bubbles: true, detail: { area: withArea } })");
        // The only "change" events the script sends are the two that existed before (the position button); a map click never sends one (it would move the map at every click).
        Regex.Count(code, @"notifyChange\(").ShouldBe(3, "the definition and the two calls of the position button");
        var setFromMap = code[code.IndexOf("parts.setFromMap = ", StringComparison.Ordinal)..code.IndexOf("map.on('click'", StringComparison.Ordinal)];
        setFromMap.ShouldContain("parts.signal();");
        setFromMap.ShouldNotContain("notifyChange");
        setFromMap.ShouldNotContain("new Event('change'");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-4")]
    public void PlaceScript_TheTipShowsWhileTheMapRunsAndNoPointIsSet()
    {
        var code = File.ReadAllText(Js("location-picker.js"));

        code.ShouldContain("root.querySelector('[data-map-tip]')");
        code.ShouldContain("tip.hidden = start !== null;");
        code.ShouldContain("tip.hidden = true;");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-4")]
    public void PhotoScript_SetsReadyItself_AndSendsOneSignalAfterEveryResult_AlsoAfterALateTooLarge()
    {
        var code = File.ReadAllText(Js("listing-photos.js"));

        code.ShouldContain("container?.setAttribute('data-photos-ready', '');");
        code.ShouldContain("new CustomEvent('photos-changed', { bubbles: true })");
        // Every way out of the change handler that ends a selection sends the signal: nothing chosen, too many, wrong type, too large without a way to shrink, too large after shrinking, a result.
        Regex.Count(code, @"changed\(\);").ShouldBe(6);
        var late = code[code.IndexOf("say(output, input.dataset.messageCompressFailed);", StringComparison.Ordinal)..];
        late.IndexOf("changed();", StringComparison.Ordinal).ShouldBeLessThan(late.IndexOf("return;", StringComparison.Ordinal));
        code.ShouldNotContain(".style");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-2")]
    public void Note_UsesTheTextsOfTheServerOnly_ChangesNoAddress_AndNeverUsesABehavior()
    {
        var code = WithoutComments(Code());

        code.ShouldContain("note.dataset.textReady");
        code.ShouldContain("note.dataset.textProgress");
        code.ShouldContain("note.dataset.wordDone");
        code.ShouldContain("heading.textContent = message;");
        code.ShouldContain("target.scrollIntoView({ block: 'center' });");
        code.ShouldContain("target.focus({ preventScroll: true });");
        code.ShouldContain("event.preventDefault();");
        code.ShouldNotContain("behavior");
        code.ShouldNotContain("location.hash");
        code.ShouldNotContain("location.href");
        code.ShouldNotContain("history.");
        code.ShouldNotContain("innerHTML");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-2")]
    public void Note_ReadyIsWrittenFromTheServersTextAndOnlyWhenNoServerErrorIsOpen()
    {
        var code = Code();

        code.ShouldContain("const serverError = note.hasAttribute('data-has-errors');");
        code.ShouldContain("const message = required && !serverError");
        code.ShouldContain("? note.dataset.textReady");
        WithoutComments(code).ShouldNotContain("Ready to hang");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-2")]
    public void Note_AWrongFieldCountsAsMissing_UntilThePersonChangesIt()
    {
        var code = Code();

        code.ShouldContain("matches('[aria-invalid=\"true\"]')");
        code.ShouldContain("const ok = !stale.has(line.key) && NOTE_RULES[line.key]();");
        code.ShouldContain("stale.delete(line.key);");
        foreach (var signal in new[] { "'input'", "'change'", "'place-changed'", "'photos-changed'" })
        {
            code.ShouldContain(signal);
        }

        code.ShouldContain("window.addEventListener('pageshow', refresh);");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-2")]
    public void Note_AnnouncesOneSecondAfterTheLastChange_OnlyWhenTheTextChanged_NeverOnLoading()
    {
        var code = Code();

        code.ShouldContain("const ANNOUNCE_DELAY_MS = 1000;");
        code.ShouldContain("if (announced === null) {");
        code.ShouldContain("window.clearTimeout(timer);");
        code.ShouldContain("current !== announced");
        var first = code[code.IndexOf("if (announced === null) {", StringComparison.Ordinal)..];
        first.IndexOf("return;", StringComparison.Ordinal).ShouldBeLessThan(first.IndexOf("window.clearTimeout(timer);", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-2")]
    public void Note_TheRulesAreTheSimpleOnesOfTheServer()
    {
        var code = Code();

        code.ShouldContain("return length >= 3 && length <= 100;");
        code.ShouldContain("numberIn('latitude', 90) && numberIn('longitude', 180)");
        code.ShouldContain("fieldValue('whereNowName').trim().length >= 2");
        code.ShouldContain("boxes.filter((box) => !box.checked).length + added");
        code.ShouldContain("A sighting is an answer too");
    }
}
