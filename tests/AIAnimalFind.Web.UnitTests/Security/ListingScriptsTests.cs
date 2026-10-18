using System.Text.RegularExpressions;
using AIAnimalFind.Web.UnitTests.TestSupport;

namespace AIAnimalFind.Web.UnitTests.Security;

/// <summary>
/// Static rules for the two scripts of the listing form (ADR-0014): same-origin modules that store nothing, send nothing, build no HTML
/// from text and use the position only for the two visible input fields.
/// </summary>
public sealed partial class ListingScriptsTests
{
    private static readonly string[] _scripts = ["listing-location.js", "listing-photos.js"];

    private static string Read(string name) => File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "js", name));

    [GeneratedRegex(@"\b(localStorage|sessionStorage|indexedDB|document\.cookie|fetch\s*\(|XMLHttpRequest|sendBeacon|WebSocket|eval\s*\(|new\s+Function|innerHTML|outerHTML|insertAdjacentHTML|document\.write|import\s*\(|importScripts|postMessage|console\.)")]
    private static partial Regex Forbidden();

    [Theory]
    [InlineData("listing-location.js")]
    [InlineData("listing-photos.js")]
    public void Script_UsesNoStorageNetworkOrHtmlInjection(string name)
    {
        var code = string.Join('\n', Read(name).Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));

        Forbidden().Matches(code).Select(m => m.Value).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("listing-location.js")]
    [InlineData("listing-photos.js")]
    public void Script_HasNoImportsAndNoThirdPartyAddress(string name)
    {
        var code = Read(name);

        Regex.IsMatch(code, @"^\s*import\s", RegexOptions.Multiline).ShouldBeFalse();
        code.ShouldNotContain("http://");
        code.ShouldNotContain("https://");
    }

    [Fact]
    public void Location_AsksOnlyOnAClickAndNeverWatches()
    {
        var code = Read("listing-location.js");

        code.ShouldContain("getCurrentPosition");
        code.ShouldNotContain("watchPosition");
        var click = code.IndexOf("addEventListener('click'", StringComparison.Ordinal);
        click.ShouldBeGreaterThan(0);
        code.IndexOf("getCurrentPosition", StringComparison.Ordinal).ShouldBeGreaterThan(click);
    }

    [Fact]
    public void Location_WritesTheConfiguredDecimalsIntoTheTwoFieldsOnly()
    {
        var code = Read("listing-location.js");

        code.ShouldContain("latitude.value = position.coords.latitude.toFixed(decimals)");
        code.ShouldContain("button.dataset.decimals ?? '6'");
        code.ShouldContain("longitude.value = position.coords.longitude.toFixed(decimals)");
        Regex.Count(code, @"position.coords").ShouldBe(2);
    }

    [Fact]
    public void Location_TheButtonStaysHiddenUntilTheScriptShowsIt()
    {
        var markup = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Listings", "LocationFields.razor"));

        Regex.IsMatch(markup, @"<button[^>]*\bhidden\b[^>]*data-location-button", RegexOptions.Singleline).ShouldBeTrue();
        Read("listing-location.js").ShouldContain("button.hidden = false");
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
        var code = Read("listing-location.js");

        code.ShouldContain("[data-default-today]");
        code.ShouldContain("if (!input.value)");
        code.ShouldContain("now.getFullYear()");
        code.ShouldNotContain("toISOString");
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
    public void Location_SearchPageAsksForThreeDecimals_TheListingFormKeepsTheSixDefault()
    {
        var search = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Pages", "Listings", "SearchListings.razor"));
        var form = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Listings", "LocationFields.razor"));

        search.ShouldContain("data-decimals=\"3\"");
        form.ShouldNotContain("data-decimals");
        Read("listing-location.js").ShouldContain("parsed <= 6 ? parsed : 6");
    }
}
