using System.Text.RegularExpressions;
using AIAnimalFind.Web.UnitTests.TestSupport;

namespace AIAnimalFind.Web.UnitTests.Security;

/// <summary>
/// Static rules for the two scripts of the listing form (ADR-0014): same-origin modules that store nothing, send nothing, build no HTML
/// from text and use the position only for the two visible input fields.
/// </summary>
public sealed partial class ListingScriptsTests
{
    private static readonly string[] _scripts = ["location-picker.js", "listing-photos.js"];

    private static string Read(string name) => File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "js", name));

    [GeneratedRegex(@"\b(localStorage|sessionStorage|indexedDB|document\.cookie|XMLHttpRequest|sendBeacon|WebSocket|eval\s*\(|new\s+Function|innerHTML|outerHTML|insertAdjacentHTML|document\.write|import\s*\(|importScripts|postMessage|console\.)")]
    private static partial Regex Forbidden();

    [Theory]
    [InlineData("location-picker.js")]
    [InlineData("listing-photos.js")]
    public void Script_UsesNoStorageOtherNetworkOrHtmlInjection(string name)
    {
        var code = string.Join('\n', Read(name).Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));

        Forbidden().Matches(code).Select(m => m.Value).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("location-picker.js")]
    [InlineData("listing-photos.js")]
    public void Script_HasNoImportsAndNoThirdPartyAddress(string name)
    {
        var code = Read(name);

        Regex.IsMatch(code, @"^\s*import\s", RegexOptions.Multiline).ShouldBeFalse();
        code.ShouldNotContain("http://");
        code.ShouldNotContain("https://");
    }

    [Fact]
    public void Photos_DoNotUseTheNetwork()
    {
        Regex.IsMatch(Read("listing-photos.js"), @"\bfetch\s*\(").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-2/S3")]
    public void Location_AsksOnlyOnAClickAndNeverWatches()
    {
        var code = Read("location-picker.js");

        Regex.Count(code, "getCurrentPosition").ShouldBe(1);
        code.ShouldNotContain("watchPosition");
        var click = code.IndexOf("addEventListener('click'", StringComparison.Ordinal);
        click.ShouldBeGreaterThan(0);
        code.IndexOf("getCurrentPosition", StringComparison.Ordinal).ShouldBeGreaterThan(click);

        // The call sits inside the click handler of the button, before the next top-level function.
        var handler = code[click..code.IndexOf("function initAddressSearch", StringComparison.Ordinal)];
        handler.ShouldContain("getCurrentPosition");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-2/S2")]
    public void Location_TimesOutAfterTenSeconds_AndAFailureOnlyShowsTheDeniedText()
    {
        var code = Read("location-picker.js");

        code.ShouldContain("{ enableHighAccuracy: true, timeout: 10000, maximumAge: 60000 }");
        code.ShouldContain("say(button.dataset.deniedText)");
        code.ShouldContain("if (!('geolocation' in navigator))");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-2/S4")]
    public void Location_AnAccuracyWorseThan1000Metres_ShowsTheApproximateText()
    {
        var code = Read("location-picker.js");

        code.ShouldContain("position.coords.accuracy > 1000");
        code.ShouldContain("button.dataset.approximateText");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-2/S1")]
    [Trait("AC", "FEAT-008/US-2/S5")]
    public void Location_WritesTheConfiguredDecimalsIntoTheTwoFieldsOnly_AndSendsNothing()
    {
        var code = Read("location-picker.js");

        code.ShouldContain("latitude.value = position.coords.latitude.toFixed(decimals)");
        code.ShouldContain("longitude.value = position.coords.longitude.toFixed(decimals)");
        code.ShouldContain("decimalsOf(button, 5)");
        Regex.Count(code, @"position\.coords\.(latitude|longitude)").ShouldBe(2);
        Regex.Count(code, @"position\.coords").ShouldBe(4);
        Regex.Count(code, @"\bfetch\s*\(").ShouldBe(1, "the only request is the address search");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public void Picker_TheOnlyRequestIsTheSameSitePost_WithoutCookiesCacheOrRedirects()
    {
        var code = Read("location-picker.js");

        Regex.Count(code, @"\bfetch\s*\(").ShouldBe(1);
        code.ShouldContain("await fetch(searchUrl, {");
        code.ShouldContain("method: 'POST'");
        code.ShouldContain("credentials: 'same-origin'");
        code.ShouldContain("cache: 'no-store'");
        code.ShouldContain("redirect: 'error'");
        code.ShouldContain("const searchUrl = root.dataset.searchUrl;");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public void Picker_ShowsServerAndGeocoderTextWithTextContentOnly()
    {
        var code = Read("location-picker.js");

        code.ShouldContain("choice.textContent = item.label");
        code.ShouldContain("note.textContent = body.attribution");
        code.ShouldContain("status.textContent = text ?? ''");
        code.ShouldNotContain("innerHTML");
        code.ShouldNotContain("createContextualFragment");
        code.ShouldNotContain("DOMParser");
        code.ShouldNotContain("setAttribute('style'");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S11")]
    public void Picker_AfterAChoice_TheFocusMovesToTheLatitudeField_AndTheEmptyListIsHidden()
    {
        var code = Read("location-picker.js");

        var choose = code[code.IndexOf("const choose =", StringComparison.Ordinal)..code.IndexOf("const render =", StringComparison.Ordinal)];
        choose.ShouldContain("results.replaceChildren();");
        choose.ShouldContain("results.hidden = true;");
        choose.IndexOf("latitude.focus();", StringComparison.Ordinal).ShouldBeGreaterThan(choose.IndexOf("results.replaceChildren();", StringComparison.Ordinal));
        code.ShouldContain("results.hidden = false;");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void Picker_SearchesOnlyOnAnExplicitClickOrEnter_NeverWhileTyping()
    {
        var code = Read("location-picker.js");

        Regex.Count(code, @"\bsearch\(\);").ShouldBe(2);
        code.ShouldContain("button.addEventListener('click', (event) => {");
        code.ShouldContain("event.key === 'Enter'");
        code.ShouldNotContain("query.addEventListener('input'");
        code.ShouldNotContain("query.addEventListener('keyup'");
        code.ShouldNotContain("setTimeout");
        code.ShouldNotContain("setInterval");
        code.ShouldContain("text.length < MIN_QUERY");
        code.ShouldContain("text.length > MAX_QUERY");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S2")]
    public void Picker_TheFieldsAreTheSourceOfTruth_ClickAndDragWriteTheFieldsAndTypingMovesThePin()
    {
        var code = Read("location-picker.js");

        code.ShouldContain("map.on('click'");
        code.ShouldContain("marker.on('dragend'");
        code.ShouldContain("draggable: true");
        code.ShouldContain("latitude.addEventListener('change', follow)");
        code.ShouldContain("longitude.addEventListener('change', follow)");
        code.ShouldContain("radius?.addEventListener('change', updateCircle)");
        code.ShouldContain("latitude.value = lat.toFixed(parts.decimals)");
        code.ShouldContain("decimalsOf(root, 5)");
        code.ShouldContain(".wrap()");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S10")]
    public void Picker_WithoutLeaflet_NothingThrows_AndTheTextAndFieldsStay()
    {
        var code = Read("location-picker.js");

        code.ShouldContain("const leaflet = window.L;");
        code.ShouldContain("leaflet && typeof leaflet.map === 'function'");
        code.ShouldContain("} catch {");
        code.ShouldContain("root.dataset.mapEnabled === 'true'");
        code.ShouldContain("[data-map-fallback]");
        Regex.IsMatch(code, @"^\s*(import|export)\s", RegexOptions.Multiline).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void Picker_TheAttributionIsClonedFromTheLinkInThePage_NotBuiltFromText()
    {
        var code = Read("location-picker.js");

        code.ShouldContain("source.cloneNode(true)");
        code.ShouldContain("attributionControl: false");
        code.ShouldNotContain("openstreetmap");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void Leaflet_IsVendoredWithItsLicence_AndEveryFileMatchesTheRecordedSha256()
    {
        var folder = Path.Combine(SourceTree.WebProject, "wwwroot", "lib", "leaflet");
        var readme = File.ReadAllText(Path.Combine(folder, "README.md"));
        string[] files =
        [
            "leaflet.js", "leaflet.css", "LICENSE", "images/layers-2x.png", "images/layers.png", "images/marker-icon-2x.png",
            "images/marker-icon.png", "images/marker-shadow.png",
        ];

        foreach (var file in files)
        {
            var path = Path.Combine(folder, file.Replace('/', Path.DirectorySeparatorChar));
            File.Exists(path).ShouldBeTrue(file);
            var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
            readme.ShouldContain($"| `{file}` | `{hash}` |", customMessage: file);
        }

        File.ReadAllText(Path.Combine(folder, "leaflet.js")).ShouldContain("Leaflet 1.9.4, a JS library for interactive maps.");
        File.ReadAllText(Path.Combine(folder, "LICENSE")).ShouldContain("BSD 2-Clause License");
        readme.ShouldContain("leaflet@1.9.4");
        readme.ShouldContain("23fae724e282fa25745aff82ca4d394748db7d8d");
        readme.ShouldContain("https://operations.osmfoundation.org/policies/tiles/");
        readme.ShouldContain("https://operations.osmfoundation.org/policies/nominatim/");
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Count().ShouldBe(files.Length + 1, "the eight files and the README, nothing else");
    }

    [Fact]
    public void Location_TheButtonStaysHiddenUntilTheScriptShowsIt()
    {
        var markup = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Listings", "LocationPicker.razor"));

        Regex.IsMatch(markup, @"<button[^>]*\bhidden\b[^>]*data-location-button", RegexOptions.Singleline).ShouldBeTrue();
        Read("location-picker.js").ShouldContain("button.hidden = false");
    }

    [Fact]
    public void Photos_PreviewsAreBlobAddressesReleasedOnChange()
    {
        var code = Read("listing-photos.js");

        code.ShouldContain("URL.createObjectURL");
        code.ShouldContain("URL.revokeObjectURL");
        code.ShouldContain("textContent");
    }

    [Fact]
    public void Photos_TheLimitsOfTheScriptMatchTheServer()
    {
        var markup = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Listings", "PhotoPicker.razor"));

        markup.ShouldContain("data-max-count=\"5\"");
        markup.ShouldContain("data-max-bytes=\"5242880\"");
        markup.ShouldContain("data-max-side=\"2048\"");
        markup.ShouldContain("accept=\"image/jpeg,image/png,image/webp\"");
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-3/S1")]
    public void Photos_OnlyFilesOverTheLimitAreReencoded_OneAtATime_WithTheExifOrientationApplied()
    {
        var code = Read("listing-photos.js");

        code.ShouldContain("file.size > maxBytes");
        code.ShouldContain("imageOrientation: 'from-image'");
        code.ShouldNotContain("Promise.all");
        code.ShouldContain("bitmap.close()");
        code.ShouldContain("canvas.width = 0");
        code.ShouldContain("maxPixels = 50_000_000");
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-3/S2")]
    public void Photos_TheLadderIs2048At085_2048At07_1600At06_OnAWhiteBackground()
    {
        var code = Read("listing-photos.js");

        code.ShouldContain("{ side: maxSide, quality: 0.85 }, { side: maxSide, quality: 0.7 }, lastStep");
        code.ShouldContain("lastStep = { side: 1600, quality: 0.6 }");
        code.ShouldContain("fillStyle = '#ffffff'");
        code.ShouldContain("blob.size <= maxBytes");
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-3/S1")]
    public void Photos_OptimisedPhotosGetTheCaption_AndEachSelectionResetsTheBusyFlag()
    {
        var code = Read("listing-photos.js");

        code.ShouldContain("if (optimised[index] && captionText)");
        code.ShouldContain("caption.textContent = captionText");
        Regex.IsMatch(code, @"const mine = \+\+run;\s+busy = false;").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-3/S3")]
    public void Photos_WhileBusyTheFormCannotBeSent_BeforeTheSubmitOnceGuardRuns()
    {
        var code = Read("listing-photos.js");

        code.ShouldContain("if (busy)");
        code.ShouldContain("event.stopImmediatePropagation()");
        code.ShouldContain("true,");
    }

    [Fact]
    public void Location_FillsAnEmptyDateFromTheLocalClockAndNeverOverwritesAValue()
    {
        var code = Read("location-picker.js");

        code.ShouldContain("[data-default-today]");
        code.ShouldContain("if (!input.value)");
        code.ShouldContain("now.getFullYear()");
        code.ShouldNotContain("toISOString");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    [Trait("AC", "FEAT-008/US-4/S9")]
    public void Location_FoundOnlyQuestions_FollowTheTypeAndTheSightingCheckbox_AndTouchNothingElse()
    {
        var code = Read("location-picker.js");

        code.ShouldContain("[data-found-only]");
        code.ShouldContain("[data-where-now]");
        code.ShouldContain("foundBlock.hidden = type.value === 'Lost'");
        code.ShouldContain("whereNow.hidden = sighting.checked");
        code.ShouldContain("addEventListener('change', update)");
    }

    [Fact]
    public void Scripts_AreLoadedAsSameOriginModules()
    {
        var app = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "App.razor"));

        foreach (var script in _scripts)
        {
            app.ShouldContain($"<script type=\"module\" src=\"/@Assets[\"js/{script}\"]\"></script>");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S2")]
    public void Location_SearchPageAsksForThreeDecimals_TheListingFormAsksForFive()
    {
        var search = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Pages", "Listings", "SearchListings.razor"));
        var form = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Listings", "LocationPicker.razor"));

        search.ShouldContain("data-decimals=\"3\"");
        search.ShouldContain("data-radius-unit=\"km\"");
        search.ShouldContain("data-mode=\"search\"");
        form.ShouldContain("data-decimals=\"5\"");
        Read("location-picker.js").ShouldContain("parsed <= 6 ? parsed : 6");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S1")]
    public void Picker_SearchMode_DrawsTheCircleInKilometres_AndMeasuresTheMapAgainWhenTheDetailsOpen()
    {
        var code = Read("location-picker.js");

        code.ShouldContain("root.dataset.radiusUnit === 'km' ? 1000 : 1");
        code.ShouldContain("root.closest('details')?.addEventListener('toggle'");
        code.ShouldContain("controller.invalidate?.()");
        code.ShouldContain("map.invalidateSize()");
        code.ShouldContain("map.fitBounds(circle.getBounds()");
        code.ShouldContain("controller.show(Number(latitude.value), Number(longitude.value), recentre)");
        code.ShouldContain("show(Number(latitude.value), Number(longitude.value), false)");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S3")]
    public void Picker_NeverStoresThePoint_NoStorageNoCookie()
    {
        var code = Read("location-picker.js");

        code.ShouldNotContain("localStorage");
        code.ShouldNotContain("sessionStorage");
        code.ShouldNotContain("document.cookie");
        code.ShouldNotContain("history.pushState");
        code.ShouldNotContain("history.replaceState");
    }
}
