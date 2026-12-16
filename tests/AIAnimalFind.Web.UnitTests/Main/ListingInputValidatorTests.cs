using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using Microsoft.Extensions.Time.Testing;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>Web's own check of the listing form: the boundaries of the story, with Web's own texts (Main checks again).</summary>
public sealed class ListingInputValidatorTests
{
    private static readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero));
    private static readonly long[] _onePhoto = [2_000_000];

    private static ListingInputValidator Validator() => new(_time);

    private static ListingFormInput Valid(string type = "Found") => new()
    {
        Type = type,
        Species = "Cat",
        OccurredOn = "2026-10-14",
        AreaText = "Vilnius, Antakalnis",
        Latitude = "54.7234",
        Longitude = "25.3321",
        RadiusMetres = "500",
        WhereNow = type == "Found" ? "WithFinder" : null,
    };

    private static ListingFormErrors Check(ListingFormInput input, params long[] photos) => Validator().Validate(input, photos);

    [Theory]
    [Trait("AC", "FEAT-035/US-3")]
    [InlineData("a\r\nb", "a\nb")]
    [InlineData("a\rb", "a\nb")]
    [InlineData("a\r\rb", "a\n\nb")]
    [InlineData("a\r\r\nb", "a\n\nb")]
    [InlineData("a\n\rb", "a\n\nb")]
    [InlineData("a\nb", "a\nb")]
    [InlineData("", "")]
    public void Description_LineBreaksBecomeLf_AtTheEdgeOfTheForm(string posted, string expected)
    {
        var input = Valid();

        input.Description = posted;

        input.Description.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-3")]
    public void Description_Null_StaysNull_AndUnsafeCharactersAreNotSwallowed()
    {
        var input = Valid();
        input.Description = null;
        input.Description.ShouldBeNull();

        // ReplaceLineEndings would turn U+0085 (NEL) into a line break and so hide it from the check; the setter leaves it, and other control characters, for the validator to refuse.
        foreach (var unsafeText in new[] { "a\u0085b", "a\u000Bb", "a\u000Cb" })
        {
            input.Description = unsafeText;
            input.Description.ShouldBe(unsafeText);
            Check(input, _onePhoto).First("description").ShouldBe("Description contains characters that are not allowed.");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-3")]
    public void Description_ALongTextWithTwentyCrlfPasses_At1990_AndFailsAt2001AfterNormalising()
    {
        var input = Valid();
        input.Description = string.Concat(Enumerable.Repeat("x\r\n", 20)) + new string('y', 1990 - 20 - 20);
        input.Description.Length.ShouldBe(1990);
        Check(input, _onePhoto).First("description").ShouldBeNull();

        input.Description = string.Concat(Enumerable.Repeat("x\r\n", 20)) + new string('y', 2001 - 20 - 20);
        input.Description.Length.ShouldBe(2001);
        Check(input, _onePhoto).First("description").ShouldBe("Description must be at most 2000 characters.");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public void Validate_AValidFoundListing_HasNoErrors()
    {
        Check(Valid(), 2_000_000, 2_000_000).Any.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S2")]
    public void Validate_ALostListingWithoutPhotos_HasNoErrors()
    {
        Check(Valid("Lost")).Any.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S3")]
    public void Validate_FoundWithoutPhotos_SaysAddAtLeastOne()
    {
        Check(Valid("Found")).Fields["photos"].ShouldBe(["Add at least 1 photo of the animal"]);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S4")]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void Validate_PhotoCount_FiveAreFineSixAreNot(int count, bool tooMany)
    {
        var errors = Check(Valid(), [.. Enumerable.Repeat(1_000_000L, count)]);

        errors.Fields.ContainsKey("photos").ShouldBe(tooMany);
        if (tooMany)
        {
            errors.Fields["photos"].ShouldBe(["You can add up to 5 photos"]);
        }
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S4")]
    [Trait("AC", "FEAT-005/US-8/S2")]
    [InlineData(5L * 1024 * 1024, false)]
    [InlineData((5L * 1024 * 1024) + 1, true)]
    public void Validate_PhotoSize_SixMegabytesIsTheStoryMessage(long length, bool tooLarge)
    {
        var errors = Check(Valid(), length);

        errors.Fields.ContainsKey("photos").ShouldBe(tooLarge);
        if (tooLarge)
        {
            errors.Fields["photos"].ShouldBe(["Each photo must be 5 MB or smaller"]);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public void Validate_AnEmptyFile_IsNotAValidImageAndSeveralPhotosAreNumbered()
    {
        Check(Valid(), 0).Fields["photos"].ShouldBe(["This file is not a valid image"]);
        Check(Valid(), 1000, 6_000_000, 0).Fields["photos"].ShouldBe(["Photo 2: Each photo must be 5 MB or smaller", "Photo 3: This file is not a valid image"]);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("2026-10-14", null)]
    [InlineData("2026-10-15", null)]
    [InlineData("2026-10-16", "The date must not be in the future.")]
    [InlineData("2025-10-14", null)]
    [InlineData("2025-10-13", "The date must not be older than one year.")]
    [InlineData("14.10.2026", "Enter a valid date.")]
    [InlineData("", "Enter the date.")]
    [InlineData(null, "Enter the date.")]
    public void Validate_Date(string? date, string? message)
    {
        var input = Valid();
        input.OccurredOn = date;

        var errors = Check(input, _onePhoto);

        errors.First("occurredOn").ShouldBe(message);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("49", "Enter a radius from 50 m to 10 000 m.")]
    [InlineData("5", "Enter a radius from 50 m to 10 000 m.")]
    [InlineData("50", null)]
    [InlineData("10000", null)]
    [InlineData("10001", "Enter a radius from 50 m to 10 000 m.")]
    [InlineData("12.5", "Enter a radius from 50 m to 10 000 m.")]
    [InlineData("-100", "Enter a radius from 50 m to 10 000 m.")]
    [InlineData("", "Enter a radius from 50 m to 10 000 m.")]
    public void Validate_Radius(string radius, string? message)
    {
        var input = Valid();
        input.RadiusMetres = radius;

        Check(input, _onePhoto).First("radiusMetres").ShouldBe(message);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData(2000, false)]
    [InlineData(2001, true)]
    public void Validate_Description_TwoThousandCharacters(int length, bool tooLong)
    {
        var input = Valid();
        input.Description = new string('a', length);

        Check(input, _onePhoto).First("description").ShouldBe(tooLong ? "Description must be at most 2000 characters." : null);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("54.7234", "25.3321", true)]
    [InlineData("-90", "-180", true)]
    [InlineData("90", "180", true)]
    [InlineData("90.000001", "25", false)]
    [InlineData("54", "180.5", false)]
    [InlineData("54,7234", "25.3321", false)]
    [InlineData("54.1234567", "25", false)]
    [InlineData("54", "25.1234567", false)]
    [InlineData("north", "25", false)]
    [InlineData("", "25", false)]
    [InlineData("54", "", false)]
    [InlineData("NaN", "25", false)]
    public void Validate_Coordinates(string latitude, string longitude, bool valid)
    {
        var input = Valid();
        input.Latitude = latitude;
        input.Longitude = longitude;

        var errors = Check(input, _onePhoto);

        (errors.First("latitude") is null && errors.First("longitude") is null).ShouldBe(valid);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData(null, "area")]
    [InlineData("ab", "area")]
    [InlineData("  ab  ", "area")]
    [InlineData("abc", null)]
    public void Validate_Area(string? area, string? expected)
    {
        var input = Valid();
        input.AreaText = area;

        (Check(input, _onePhoto).First("areaText") is null).ShouldBe(expected is null);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Validate_AreaOfOneHundredAndOneCharacters_IsTooLong()
    {
        var input = Valid();
        input.AreaText = new string('a', 101);

        Check(input, _onePhoto).First("areaText").ShouldBe(UiText.AreaInvalid);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData(",,,")]
    [InlineData("...")]
    [InlineData(" - - ")]
    public void Validate_AreaOfOnlyPunctuation_IsRefused(string area)
    {
        var input = Valid();
        input.AreaText = area;

        Check(input, _onePhoto).First("areaText").ShouldBe(UiText.AreaInvalid);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Validate_ChoicesAndOptionalTexts()
    {
        var input = Valid();
        input.Type = "Stolen";
        input.Species = "Dragon";
        input.Size = "Huge";
        input.Collar = "Maybe";
        input.Breed = new string('b', 61);
        input.Colour = new string('c', 101);
        input.ChipNumber = "98_51";

        var errors = Check(input, _onePhoto);

        errors.Fields.Keys.ShouldBe(["type", "species", "size", "collar", "breed", "colour", "chipNumber"], ignoreOrder: true);
    }

    [Fact]
    public void Validate_EmptyOptionalChoices_AreFine()
    {
        var input = Valid();
        input.Size = string.Empty;
        input.Collar = null;
        input.ChipNumber = "  ";

        Check(input, _onePhoto).Any.ShouldBeFalse();
    }

    [Fact]
    public void Validate_EveryMessage_IsWebsOwnText()
    {
        var input = new ListingFormInput { RadiusMetres = "x" };

        var errors = Check(input);

        errors.Fields.Values.SelectMany(m => m).ShouldAllBe(message => message.EndsWith('.') || message.StartsWith("Add at least", StringComparison.Ordinal) || message == UiText.LatitudeInvalid);
    }

    [Fact]
    public void Validate_NullArguments_Throw()
    {
        Should.Throw<ArgumentNullException>(() => Validator().Validate(null!, []));
        Should.Throw<ArgumentNullException>(() => Validator().Validate(Valid(), null!));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public void Limits_MatchTheGateOfTheUpload()
    {
        ListingInputValidator.MaxRequestBytes.ShouldBe(AIAnimalFind.Web.Hosting.UploadBodySizeMiddleware.MaxBodyBytes);
        ListingInputValidator.MaxPhotos.ShouldBe(5);
        ListingInputValidator.MaxPhotoBytes.ShouldBe(5 * 1024 * 1024);
    }

    [Theory]
    [Trait("AC", "FEAT-006/US-2/S2")]
    [InlineData("areaText", "Vilnius ‮ Antakalnis", "Area contains characters that are not allowed.")]
    [InlineData("description", "hello ​ world", "Description contains characters that are not allowed.")]
    [InlineData("description", "\u0085leading", "Description contains characters that are not allowed.")]
    [InlineData("description", "tag \U000E0041", "Description contains characters that are not allowed.")]
    [InlineData("breed", "Mix\u0007", "Breed contains characters that are not allowed.")]
    [InlineData("colour", "Grey\nBlack", "Colour contains characters that are not allowed.")]
    public void Validate_UnsafeCharacters_GetTheFieldMessage(string field, string value, string message)
    {
        var input = Valid();
        switch (field)
        {
            case "areaText":
                input.AreaText = value;
                break;
            case "description":
                input.Description = value;
                break;
            case "breed":
                input.Breed = value;
                break;
            default:
                input.Colour = value;
                break;
        }

        Check(input, 2_000_000).Fields[field].ShouldBe([message]);
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-2/S3")]
    public void Validate_EmojiAndDescriptionLineBreaks_AreAccepted()
    {
        var input = Valid();
        input.AreaText = "Kočka - \U0001F431";
        input.Description = "line one\r\nline two";

        Check(input, 2_000_000).Any.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-2/S2")]
    public void Validate_LoneSurrogate_IsRefusedButAPairIsNot()
    {
        var broken = Valid();
        broken.Description = "lone " + '\uD800' + " surrogate";
        var paired = Valid();
        paired.Description = "cat 🐱";

        Check(broken, 2_000_000).Fields["description"].ShouldBe(["Description contains characters that are not allowed."]);
        Check(paired, 2_000_000).Any.ShouldBeFalse();
    }
}
