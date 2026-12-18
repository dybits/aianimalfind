using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The photo field's markup for the browser module (FEAT-006 US-3): the limits, the texts and the live region. The JavaScript itself is a manual check.</summary>
public sealed class PhotoPickerTests : WebTestContext
{
    [Fact]
    [Trait("AC", "FEAT-006/US-3/S1")]
    public void PhotoPicker_CarriesTheLimitsAndTheTextsForTheScript()
    {
        var cut = Render<PhotoPicker>();

        var input = cut.Find("input[data-photos-input]");
        input.GetAttribute("data-max-count").ShouldBe("5");
        input.GetAttribute("data-max-bytes").ShouldBe("5242880");
        input.GetAttribute("data-max-side").ShouldBe("2048");
        input.GetAttribute("data-message-optimising").ShouldBe("Optimising photo {n} of {m}...");
        input.GetAttribute("data-message-optimised").ShouldBe("Photo optimised for upload");
        input.GetAttribute("data-message-compress-failed").ShouldBe("This photo is too large even after compression. Choose a smaller one.");
        input.GetAttribute("data-message-too-large").ShouldBe("Each photo must be 5 MB or smaller");
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-3/S1")]
    public void PhotoPicker_HasAPoliteLiveRegionForTheProgress()
    {
        var cut = Render<PhotoPicker>();

        var region = cut.Find("[data-photos-messages]");
        region.GetAttribute("role").ShouldBe("status");
        region.GetAttribute("aria-live").ShouldBe("polite");
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-3/S4")]
    public void PhotoPicker_WithoutScript_IsAPlainFileInputWithTheServerLimitsUnchanged()
    {
        var cut = Render<PhotoPicker>();

        var input = cut.Find("input#photos");
        input.GetAttribute("type").ShouldBe("file");
        input.GetAttribute("name").ShouldBe("photos");
        input.GetAttribute("accept").ShouldBe("image/jpeg,image/png,image/webp");
        input.HasAttribute("multiple").ShouldBeTrue();
        cut.Find("label[for=photos]").TextContent.ShouldContain("5 MB each");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-4")]
    public void PhotoPicker_TheBigAreaIsTheLabelOfTheInput_AndTheInputStandsBeforeIt()
    {
        var cut = Render<PhotoPicker>();

        var label = cut.Find("label[for=photos]");
        label.ClassList.ShouldContain("lp-drop");
        label.QuerySelector("svg.i")!.GetAttribute("aria-hidden").ShouldBe("true");
        label.QuerySelector(".lp-drop-title")!.TextContent.ShouldBe("Choose photos");
        label.QuerySelector(".lp-drop-note")!.TextContent.ShouldBe("Photos (up to 5, JPEG, PNG or WebP, 5 MB each)");
        cut.Find("input#photos").NextElementSibling.ShouldBe(label);
        cut.FindAll("label[for=photos]").Count.ShouldBe(1);
        label.Closest(".field").ShouldBe(cut.Find("input#photos").Closest(".field"), "the script finds the messages and the list through this field");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-4")]
    public void PhotoPicker_TheServerNeverWritesReady_SoWithoutTheScriptTheNativeInputStaysVisible()
    {
        var cut = Render<PhotoPicker>();

        cut.FindAll("[data-photos-ready]").ShouldBeEmpty();
        cut.Find("input#photos").HasAttribute("hidden").ShouldBeFalse();
        cut.Markup.ShouldNotContain("style=");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-4")]
    public void PhotoPicker_FourEmptyPlacesAreDecoration_AndTheListOfPreviewsIsOneListInTheField()
    {
        var cut = Render<PhotoPicker>();

        var slots = cut.Find(".lp-slots");
        slots.GetAttribute("aria-hidden").ShouldBe("true");
        slots.Children.Length.ShouldBe(4);
        slots.TextContent.ShouldBeEmpty();
        cut.FindAll("ul[data-photos-preview]").Count.ShouldBe(1);
        cut.Find(".field").QuerySelector("[data-photos-preview]").ShouldNotBeNull();
        cut.Find(".field").QuerySelector("[data-photos-messages]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-4")]
    public void PhotoPicker_TheReselectNoticeStandsDirectlyUnderTheField_WithoutASecondIcon()
    {
        var cut = Render<PhotoPicker>(p => p.Add(x => x.Errors, ListingFormErrors.None with { ReselectPhotos = true }));

        var notice = cut.Find("p.notice.notice-warn");
        notice.PreviousElementSibling!.ClassList.ShouldContain("field");
        notice.TextContent.ShouldBe(UiText.ReselectPhotos);
        notice.QuerySelectorAll("svg").Length.ShouldBe(0);
    }
}
