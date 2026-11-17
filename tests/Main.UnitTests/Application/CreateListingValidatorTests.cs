using FluentValidation.Results;
using Main.Application.Listings;
using Main.Application.Listings.Create;
using Main.Application.Photos;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Main.UnitTests.Application;

/// <summary>Every boundary of the create form (design section 3.1, story US-1 and US-8) and the error code each violation gets.</summary>
public sealed class CreateListingValidatorTests
{
    private readonly FakeTimeProvider _time = new(ListingBuilder.Now);
    private readonly ListingsOptions _options = new();

    private CreateListingValidator Validator() => new(_time, Options.Create(_options));

    private ValidationResult Validate(CreateListingCommand command) => Validator().Validate(command);

    private IReadOnlyDictionary<string, string[]> Errors(CreateListingCommand command) => ValidationErrors.From(Validate(command));

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public void Validate_AValidFoundListing_HasNoErrors()
    {
        Validate(CreateListingFixture.Command()).IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S2")]
    public void Validate_AValidLostListingWithoutPhotos_HasNoErrors()
    {
        Validate(CreateListingFixture.Command(ListingType.Lost, photos: 0)).IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S3")]
    public void Validate_FoundWithoutPhotos_NeedsAtLeastOne()
    {
        Errors(CreateListingFixture.Command(ListingType.Found, photos: 0))["photos"].ShouldBe([DomainErrorCodes.PhotosFoundNeedsOne]);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S4")]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public void Validate_PhotoCount_FiveAreAllowedSixAreNot(int photos, bool valid)
    {
        var errors = Errors(CreateListingFixture.Command(photos: photos));

        errors.ContainsKey("photos").ShouldBe(!valid);
        if (!valid)
        {
            errors["photos"].ShouldBe([DomainErrorCodes.PhotosTooMany]);
        }
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S4")]
    [Trait("AC", "FEAT-005/US-8/S2")]
    [InlineData(5L * 1024 * 1024, true)]
    [InlineData((5L * 1024 * 1024) + 1, false)]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void Validate_PhotoSize_FiveMegabytesAreAllowedOneByteMoreIsNot(long length, bool valid)
    {
        var command = CreateListingFixture.Command(photos: 1) with { Photos = [new PhotoUpload(length, () => new MemoryStream())] };

        var errors = Errors(command);

        errors.ContainsKey("photos[0]").ShouldBe(!valid);
        if (!valid)
        {
            errors["photos[0]"].ShouldBe([length == 0 ? PhotoErrorCodes.InvalidImage : PhotoErrorCodes.TooLarge]);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public void Validate_EachOversizedPhoto_IsReportedAtItsIndex()
    {
        var command = CreateListingFixture.Command(photos: 3) with
        {
            Photos = [CreateListingFixture.Upload(), CreateListingFixture.Upload(6_000_000), CreateListingFixture.Upload(7_000_000)],
        };

        Errors(command).Keys.ShouldBe(["photos[1]", "photos[2]"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S2")]
    public void Validate_ThePhotoLimitIsConfigurable()
    {
        _options.MaxPhotos = 3;

        Errors(CreateListingFixture.Command(photos: 4))["photos"].ShouldBe([DomainErrorCodes.PhotosTooMany]);
        Validate(CreateListingFixture.Command(photos: 3)).IsValid.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("2026-10-14", true)]
    [InlineData("2026-10-15", true)]
    [InlineData("2026-10-16", false)]
    [InlineData("2025-10-14", true)]
    [InlineData("2025-10-13", false)]
    public void Validate_OccurredOn_IsBetweenAYearAgoAndTomorrowForTheEasternmostTimeZone(string date, bool valid)
    {
        // Now is 2026-10-14 12:00 UTC; UTC+14 is already 2026-10-15 02:00.
        var errors = Errors(CreateListingFixture.Command(photos: 1, occurredOn: DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));

        errors.ContainsKey("occurredOn").ShouldBe(!valid);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Validate_OccurredOn_FutureAndTooOldHaveTheirOwnCodes()
    {
        Errors(CreateListingFixture.Command(photos: 1, occurredOn: new DateOnly(2027, 1, 1)))["occurredOn"].ShouldBe([CreateListingValidator.OccurredOnInFuture]);
        Errors(CreateListingFixture.Command(photos: 1, occurredOn: new DateOnly(2020, 1, 1)))["occurredOn"].ShouldBe([CreateListingValidator.OccurredOnTooOld]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Validate_OccurredOn_DependsOnTheClock()
    {
        var tomorrow = CreateListingFixture.Command(photos: 1, occurredOn: new DateOnly(2026, 10, 15));
        var early = new CreateListingValidator(new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 9, 59, 0, TimeSpan.Zero)), Options.Create(_options));
        var late = new CreateListingValidator(new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 10, 0, 0, TimeSpan.Zero)), Options.Create(_options));

        ValidationErrors.From(early.Validate(tomorrow)).ShouldContainKey("occurredOn");
        ValidationErrors.From(late.Validate(tomorrow)).ShouldNotContainKey("occurredOn");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData(49, false)]
    [InlineData(50, true)]
    [InlineData(10_000, true)]
    [InlineData(10_001, false)]
    [InlineData(5, false)]
    public void Validate_Radius_FiftyToTenThousand(int radius, bool valid)
    {
        var errors = Errors(CreateListingFixture.Command(photos: 1) with { RadiusMetres = radius });

        errors.ContainsKey("radiusMetres").ShouldBe(!valid);
        if (!valid)
        {
            errors["radiusMetres"].ShouldBe([DomainErrorCodes.RadiusOutOfRange]);
        }
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData(2000, true)]
    [InlineData(2001, false)]
    public void Validate_Description_TwoThousandCharacters(int length, bool valid)
    {
        Errors(CreateListingFixture.Command(photos: 1) with { Description = new string('a', length) }).ContainsKey("description").ShouldBe(!valid);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void Validate_AreaText_ThreeToOneHundred(int length, bool valid)
    {
        Errors(CreateListingFixture.Command(photos: 1) with { AreaText = new string('a', length) }).ContainsKey("areaText").ShouldBe(!valid);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Validate_AreaText_IsTrimmedFirst()
    {
        Errors(CreateListingFixture.Command(photos: 1) with { AreaText = "  ab  " }).ShouldContainKey("areaText");
        Validate(CreateListingFixture.Command(photos: 1) with { AreaText = "  abc  " }).IsValid.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData(91, 0, "latitude", DomainErrorCodes.LatitudeOutOfRange)]
    [InlineData(-91, 0, "latitude", DomainErrorCodes.LatitudeOutOfRange)]
    [InlineData(0, 181, "longitude", DomainErrorCodes.LongitudeOutOfRange)]
    [InlineData(0, -181, "longitude", DomainErrorCodes.LongitudeOutOfRange)]
    [InlineData(54.1234567, 25, "latitude", DomainErrorCodes.LatitudePrecision)]
    [InlineData(54, 25.1234567, "longitude", DomainErrorCodes.LongitudePrecision)]
    public void Validate_Coordinates_RangeAndSixDecimals(double latitude, double longitude, string field, string code)
    {
        Errors(CreateListingFixture.Command(photos: 1) with { Latitude = latitude, Longitude = longitude })[field].ShouldBe([code]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Validate_BreedAndColourLengths()
    {
        Validate(CreateListingFixture.Command(photos: 1) with { Breed = new string('b', 60), Colour = new string('c', 100) }).IsValid.ShouldBeTrue();
        Errors(CreateListingFixture.Command(photos: 1) with { Breed = new string('b', 61) })["breed"].ShouldBe([DomainErrorCodes.BreedTooLong]);
        Errors(CreateListingFixture.Command(photos: 1) with { Colour = new string('c', 101) })["colour"].ShouldBe([DomainErrorCodes.ColourTooLong]);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("985112345678901", true)]
    [InlineData("ABC123def456ghi789jkl01", true)]
    [InlineData("ABC123def456ghi789jkl012", false)]
    [InlineData("98 51", true)]
    [InlineData("98-51", true)]
    [InlineData("98_51", false)]
    public void Validate_ChipNumber_LettersAndDigitsUpToTwentyThree(string? chip, bool valid)
    {
        Errors(CreateListingFixture.Command(photos: 1) with { ChipNumber = chip }).ContainsKey("chipNumber").ShouldBe(!valid);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S3")]
    public void CreateValidator_ChipWithSymbol_GivesCharactersCode()
    {
        Errors(CreateListingFixture.Command(photos: 1) with { ChipNumber = "98102000012345!" })["chipNumber"].ShouldBe([DomainErrorCodes.ChipNumberCharacters]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S4")]
    public void CreateValidator_24Letters_GivesInvalidCode()
    {
        Errors(CreateListingFixture.Command(photos: 1) with { ChipNumber = new string('A', 24) })["chipNumber"].ShouldBe([DomainErrorCodes.ChipNumberInvalid]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S2")]
    public void CreateValidator_SpacesAndDashes_Pass()
    {
        Errors(CreateListingFixture.Command(photos: 1) with { ChipNumber = "981 020-000 123 456" }).ContainsKey("chipNumber").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Validate_SightingOnly_IsForFoundListingsOnly()
    {
        Validate(CreateListingFixture.Command(ListingType.Found, photos: 1, sightingOnly: true)).IsValid.ShouldBeTrue();
        Errors(CreateListingFixture.Command(ListingType.Lost, photos: 0, sightingOnly: true))["sightingOnly"].ShouldBe([DomainErrorCodes.SightingOnlyNotFound]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Validate_UndefinedEnumValues_AreRejectedWithTheirCodes()
    {
        var errors = Errors(CreateListingFixture.Command(photos: 1) with { Type = (ListingType)9, Species = (Species)9, Size = (AnimalSize)9, Collar = (CollarInfo)9 });

        errors["type"].ShouldBe([CreateListingValidator.TypeInvalid]);
        errors["species"].ShouldBe([CreateListingValidator.SpeciesInvalid]);
        errors["size"].ShouldBe([CreateListingValidator.SizeInvalid]);
        errors["collar"].ShouldBe([CreateListingValidator.CollarInvalid]);
    }

    [Theory]
    [Trait("AC", "FEAT-006/US-2/S2")]
    [InlineData("areaText", "Vilnius ‮ Antakalnis", DomainErrorCodes.AreaTextUnsafe)]
    [InlineData("description", "hello ​ world", DomainErrorCodes.DescriptionUnsafe)]
    [InlineData("description", "\u0085leading", DomainErrorCodes.DescriptionUnsafe)]
    [InlineData("breed", "Mix\u0007", DomainErrorCodes.BreedUnsafe)]
    [InlineData("breed", "\tMix", DomainErrorCodes.BreedUnsafe)]
    [InlineData("colour", "Grey\nBlack", DomainErrorCodes.ColourUnsafe)]
    public void Validate_UnsafeCharacters_AreRejectedPerField(string field, string value, string code)
    {
        var command = CreateListingFixture.Command(photos: 1);
        command = field switch
        {
            "areaText" => command with { AreaText = value },
            "description" => command with { Description = value },
            "breed" => command with { Breed = value },
            _ => command with { Colour = value },
        };

        Errors(command)[field].ShouldBe([code]);
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-2/S3")]
    public void Validate_CleanTextWithEmojiAndLineBreaksInDescription_IsAccepted()
    {
        var command = CreateListingFixture.Command(photos: 1) with { AreaText = "Kočka - \U0001F431", Description = "line one\r\nline two" };

        Validate(command).IsValid.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-006/US-2/S2")]
    [InlineData("+3706‮0000000", DomainErrorCodes.PhoneUnsafe)]
    [InlineData("\u0085+37060000000", DomainErrorCodes.PhoneUnsafe)]
    [InlineData("abc", DomainErrorCodes.PhoneInvalid)]
    public void Validate_Phone_UnsafeCharactersGetTheirOwnCode(string phone, string code)
    {
        var command = CreateListingFixture.Command(photos: 1) with { ShowPhone = true, Phone = phone };

        Errors(command)["phone"].ShouldBe([code]);
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-2/S2")]
    public void Validate_PhoneWithoutConsent_IsIgnoredEvenWhenUnsafe()
    {
        var command = CreateListingFixture.Command(photos: 1) with { ShowPhone = false, Phone = "bad‮" };

        Validate(command).IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-2/S2")]
    public void Domain_UnsafeText_IsRefusedByTheAggregateToo()
    {
        var raw = ListingBuilder.New(description: "a‮b");

        Should.Throw<DomainException>(() => Listing.Create(raw, ListingBuilder.Now)).Code.ShouldBe(DomainErrorCodes.DescriptionUnsafe);
        Should.Throw<DomainException>(() => AreaText.Create("x​y")).Code.ShouldBe(DomainErrorCodes.AreaTextUnsafe);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Validate_Messages_AreCodesNeverFreeText()
    {
        var command = CreateListingFixture.Command(photos: 1) with { RadiusMetres = 5, AreaText = "x", Description = new string('a', 2001), ChipNumber = "!!" };

        foreach (var code in Errors(command).Values.SelectMany(codes => codes))
        {
            code.ShouldMatch("^[a-z][A-Za-z]*(\\.[a-z-]+)+$", $"'{code}' must be a stable code");
        }
    }

    [Fact]
    public void Constructor_NullArguments_Throw()
    {
        Should.Throw<ArgumentNullException>(() => new CreateListingValidator(null!, Options.Create(_options)));
        Should.Throw<ArgumentNullException>(() => new CreateListingValidator(_time, null!));
    }
}
