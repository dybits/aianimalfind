using AIAnimalFind.Web.Components.Listings;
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
}
