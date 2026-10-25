using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.Places;
using Microsoft.Extensions.Time.Testing;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>The texts of the location picker (FEAT-008 US-1 and US-2) are exactly the story's words.</summary>
public sealed class PickerTextsTests
{
    [Fact]
    [Trait("AC", "FEAT-008/US-1/S4")]
    [Trait("AC", "FEAT-008/US-1/S5")]
    [Trait("AC", "FEAT-008/US-1/S8")]
    public void SearchResultTexts_AreTheStoryWords()
    {
        UiText.PlaceSearchNoResults.ShouldBe("No places found. Click the map or try a different spelling.");
        UiText.PlaceSearchUnavailable.ShouldBe("Address search is temporarily unavailable. Click the map instead.");
        UiText.PlaceSearchThrottled.ShouldBe("Too many searches. Wait a minute.");
        UiText.PlaceSearchAttribution.ShouldBe("Search by OpenStreetMap Nominatim, (c) OpenStreetMap contributors");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S6")]
    public void TheInvalidPointText_IsTheStoryWords_ForBothFields()
    {
        UiText.LatitudeInvalid.ShouldBe("Choose a place on the map or enter valid coordinates");
        UiText.LongitudeInvalid.ShouldBe("Choose a place on the map or enter valid coordinates");
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S6")]
    [InlineData("91", "25.3")]
    [InlineData("-91", "25.3")]
    [InlineData("54.7", "181")]
    [InlineData("54.7", "-181")]
    [InlineData("", "")]
    [InlineData(null, null)]
    [InlineData("abc", "25.3")]
    public void Validate_AnInvalidOrMissingPoint_ShowsTheStoryText(string? latitude, string? longitude)
    {
        var validator = new ListingInputValidator(new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero)));
        var input = new ListingFormInput
        {
            Type = "Lost",
            Species = "Dog",
            OccurredOn = "2026-10-13",
            AreaText = "Vilnius, Zverynas",
            Latitude = latitude,
            Longitude = longitude,
        };

        var errors = validator.Validate(input, []);

        var shown = new[] { errors.First("latitude"), errors.First("longitude") }.Where(m => m is not null).ToList();
        shown.ShouldNotBeEmpty();
        shown.ShouldAllBe(m => m == "Choose a place on the map or enter valid coordinates");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S7")]
    public void TheSearchTextErrors_AreShortAndTellWhatToDo()
    {
        UiText.PlaceSearchTooShort.ShouldBe("Type at least 3 characters.");
        UiText.PlaceSearchTooLong.ShouldBe("Use at most 100 characters.");
        UiText.PlaceSearchUnsafe.ShouldBe("Remove hidden or control characters from the search.");
        UiText.PlaceQueryProblem(PlaceQueryProblem.TooShort).ShouldBe(UiText.PlaceSearchTooShort);
        UiText.PlaceQueryProblem(PlaceQueryProblem.TooLong).ShouldBe(UiText.PlaceSearchTooLong);
        UiText.PlaceQueryProblem(PlaceQueryProblem.UnsafeCharacters).ShouldBe(UiText.PlaceSearchUnsafe);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S10")]
    [Trait("AC", "FEAT-008/US-1/S11")]
    public void ThePickerTexts_AreTheStoryWords()
    {
        UiText.PickerMapNeedsJavaScript.ShouldBe("The map needs JavaScript. Enter the address and press Search, or type the coordinates.");
        UiText.PickerMapInstruction.ShouldBe("Use the coordinates fields as an alternative to dragging the pin.");
        UiText.PickerSearchLabel.ShouldBe("Search address or place");
        UiText.PickerSearchButton.ShouldBe("Search");
        UiText.PickerSearchHint.ShouldBe("Type a street or place, not personal details.");
        UiText.PickerMapPrivacy.ShouldBe("The map is loaded from OpenStreetMap, which sees your IP address.");
        UiText.PickerAttribution.ShouldBe("(c) OpenStreetMap contributors");
        UiText.PickerPhotosAgain.ShouldContain("Choose them again");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-2/S2")]
    [Trait("AC", "FEAT-008/US-2/S4")]
    public void TheLocationButtonTexts_AreTheStoryWords()
    {
        UiText.PickerLocationButton.ShouldBe("Use my current location");
        UiText.PickerLocationDenied.ShouldBe("We could not get your location. Click the map or search an address.");
        UiText.PickerLocationApproximate.ShouldBe("Location is approximate. Please check the pin.");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void NoPickerText_ContainsHtmlOrAScriptAddress()
    {
        var texts = typeof(UiText).GetFields().Where(f => f is { IsLiteral: true } && f.FieldType == typeof(string) && (f.Name.StartsWith("Picker", StringComparison.Ordinal) || f.Name.StartsWith("PlaceSearch", StringComparison.Ordinal)))
            .Select(f => (string)f.GetRawConstantValue()!).ToList();

        texts.Count.ShouldBeGreaterThan(20);
        texts.ShouldAllBe(text => !text.Contains('<', StringComparison.Ordinal) && !text.Contains("http", StringComparison.OrdinalIgnoreCase));
    }
}
