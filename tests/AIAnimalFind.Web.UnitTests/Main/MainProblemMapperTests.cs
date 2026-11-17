using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>Main's stable codes become the exact English texts of the story; nothing else of Main's answer is ever shown.</summary>
public sealed class MainProblemMapperTests
{
    private static MainFailure Failure(int status, string? code = null, Dictionary<string, string[]>? errors = null, TimeSpan? retryAfter = null) =>
        new(status, code, errors ?? [], retryAfter, "00-trace", null);

    public static TheoryData<string, string> StoryTexts => new()
    {
        { "photos.found-needs-one", "Add at least 1 photo of the animal" },
        { "photo.too-large", "Each photo must be 5 MB or smaller" },
        { "photo.unsupported-type", "Only JPEG, PNG or WebP photos are allowed" },
        { "photo.invalid-image", "This file is not a valid image" },
        { "photos.too-many", "You can add up to 5 photos" },
    };

    [Theory]
    [MemberData(nameof(StoryTexts))]
    [Trait("AC", "FEAT-005/US-1/S3")]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public void MapCreate_PhotoCodes_AreTheExactStoryTexts(string code, string text)
    {
        var errors = MainProblemMapper.MapCreate(Failure(400, errors: new() { ["photos"] = [code] }), photoCount: 1);

        errors.Fields["photos"].ShouldBe([text]);
        errors.Summary.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public void MapCreate_APhotoErrorOfSeveralPhotos_NamesTheNumberOfThePhoto()
    {
        var errors = MainProblemMapper.MapCreate(
            Failure(400, errors: new() { ["photos[1]"] = ["photo.unsupported-type"], ["photos[2]"] = ["photo.invalid-image"] }),
            photoCount: 3);

        errors.Fields["photos"].ShouldBe(["Photo 2: Only JPEG, PNG or WebP photos are allowed", "Photo 3: This file is not a valid image"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public void MapCreate_APhotoErrorOfASinglePhoto_HasNoNumber()
    {
        MainProblemMapper.MapCreate(Failure(400, errors: new() { ["photos[0]"] = ["photo.too-large"] }), photoCount: 1)
            .Fields["photos"].ShouldBe(["Each photo must be 5 MB or smaller"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public void MapCreate_ARefusalOfARequestWithPhotos_AsksToChooseThemAgain()
    {
        MainProblemMapper.MapCreate(Failure(400, errors: new() { ["photos[0]"] = ["photo.too-large"] }), photoCount: 2).ReselectPhotos.ShouldBeTrue();
        MainProblemMapper.MapCreate(Failure(400, errors: new() { ["areaText"] = ["areaText.length"] }), photoCount: 0).ReselectPhotos.ShouldBeFalse();
        UiText.ReselectPhotos.ShouldBe("Please select your photos again");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("occurredOn", "occurredOn.in-future", "The date must not be in the future.")]
    [InlineData("occurredOn", "occurredOn.too-old", "The date must not be older than one year.")]
    [InlineData("radiusMetres", "radius.out-of-range", "Enter a radius from 50 m to 10 000 m.")]
    [InlineData("description", "description.too-long", "Description must be at most 2000 characters.")]
    [InlineData("areaText", "areaText.length", "Enter the area, 3 to 100 characters.")]
    [InlineData("latitude", "latitude.out-of-range", UiText.LatitudeInvalid)]
    [InlineData("longitude", "longitude.precision", UiText.LongitudeInvalid)]
    [InlineData("chipNumber", "chipNumber.invalid", UiText.ChipInvalid)]
    [InlineData("chipNumber", "chipNumber.characters", UiText.ChipCharacters)]
    [InlineData("type", "type.required", UiText.TypeRequired)]
    [InlineData("species", "species.invalid", UiText.SpeciesRequired)]
    public void MapCreate_FieldCodes_AreWebsOwnTexts(string field, string code, string text)
    {
        var errors = MainProblemMapper.MapCreate(Failure(400, errors: new() { [field] = [code] }), photoCount: 0);

        errors.Fields[field].ShouldBe([text]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void MapCreate_AnUnknownCodeOnAKnownField_GetsTheGenericFieldText()
    {
        var errors = MainProblemMapper.MapCreate(Failure(400, errors: new() { ["breed"] = ["breed.brand-new-code"] }), 0);

        errors.Fields["breed"].ShouldBe([UiText.FieldInvalid]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void MapCreate_AnUnknownFieldOrNoFieldAtAll_GetsTheGenericSummary()
    {
        MainProblemMapper.MapCreate(Failure(400, errors: new() { ["somethingNew"] = ["x.y"] }), 0).Summary.ShouldBe([UiText.BadRequest]);
        MainProblemMapper.MapCreate(Failure(400), 0).Summary.ShouldBe([UiText.BadRequest]);

        var mixed = MainProblemMapper.MapCreate(Failure(400, errors: new() { ["somethingNew"] = ["x.y"], ["breed"] = ["breed.too-long"] }), 0);
        mixed.Fields.Keys.ShouldBe(["breed"]);
        mixed.Summary.ShouldBe([UiText.BadRequest]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S7")]
    public void MapCreate_DailyLimit_IsTheStoryTextAndKeepsTheWait()
    {
        var errors = MainProblemMapper.MapCreate(Failure(429, "daily-listing-limit", retryAfter: TimeSpan.FromHours(3)), photoCount: 2);

        errors.Summary.ShouldBe(["You have reached the daily limit of 5 new listings"]);
        errors.RetryAfter.ShouldBe(TimeSpan.FromHours(3));
        errors.ReselectPhotos.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S1")]
    public void MapCreate_ActiveLimit_IsTheStoryText()
    {
        MainProblemMapper.MapCreate(Failure(409, "active-listing-limit"), 0).Summary.ShouldBe(["You can have at most 20 active listings. Close one first."]);
    }

    [Fact]
    public void MapCreate_OtherConflictsAndRateLimits_HaveCalmTexts()
    {
        MainProblemMapper.MapCreate(Failure(409, "try-again"), 0).Summary.ShouldBe([UiText.TryAgainInAMoment]);
        MainProblemMapper.MapCreate(Failure(409, "something-new"), 0).Summary.ShouldBe([UiText.ReloadAndTryAgain]);
        MainProblemMapper.MapCreate(Failure(429, retryAfter: TimeSpan.FromSeconds(30)), 0).Summary.ShouldBe(["Too many requests. Try again in 30 seconds."]);
        MainProblemMapper.MapCreate(Failure(429), 0).Summary.ShouldBe([UiText.TooManyRequestsWithoutWait]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public void MapCreate_413_SaysThePhotosTogetherAreTooLarge()
    {
        MainProblemMapper.MapCreate(Failure(413), photoCount: 5).Summary.ShouldBe([UiText.UploadTooLarge]);
    }

    [Theory]
    [InlineData(415)]
    [InlineData(404)]
    [InlineData(418)]
    public void MapCreate_AnythingElse_IsTheReloadText(int status)
    {
        MainProblemMapper.MapCreate(Failure(status), 0).Summary.ShouldBe([UiText.ReloadAndTryAgain]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public void MapCreate_OutagesAndTheKeyOutage_AreTemporarilyUnavailableAndNeverEndTheSession()
    {
        MainProblemMapper.MapCreate(MainFailure.Unavailable(MainUnavailableReason.Timeout), 1).Summary.ShouldBe([UiText.PublishingUnavailable]);
        MainProblemMapper.MapCreate(Failure(503, "photo-store-unavailable"), 1).Summary.ShouldBe([UiText.PublishingUnavailable]);
        MainProblemMapper.MapCreate(Failure(503, MainFailure.AuthKeysUnavailableCode), 1).Summary.ShouldBe([UiText.PublishingUnavailable]);
        Failure(503, MainFailure.AuthKeysUnavailableCode).IsSessionEnded.ShouldBeFalse();
    }

    [Theory]
    [InlineData(404, MainReadOutcome.NotFound)]
    [InlineData(410, MainReadOutcome.Gone)]
    [InlineData(429, MainReadOutcome.Throttled)]
    [InlineData(503, MainReadOutcome.Unavailable)]
    [InlineData(400, MainReadOutcome.Other)]
    [InlineData(418, MainReadOutcome.Other)]
    [Trait("AC", "FEAT-005/US-5/S3")]
    public void ClassifyRead_MapsTheStatus(int status, MainReadOutcome expected)
    {
        MainProblemMapper.ClassifyRead(Failure(status)).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S3")]
    public void ClassifyRead_NoAnswerAndKeyOutage_AreUnavailable()
    {
        MainProblemMapper.ClassifyRead(MainFailure.Unavailable(MainUnavailableReason.ConnectionFailed)).ShouldBe(MainReadOutcome.Unavailable);
        MainProblemMapper.ClassifyRead(Failure(503, MainFailure.AuthKeysUnavailableCode)).ShouldBe(MainReadOutcome.Unavailable);
    }

    [Fact]
    public void TextOf_KnowsEveryStableCodeOfPr1AndNothingElse()
    {
        MainProblemMapper.TextOf("photo.too-large").ShouldBe("Each photo must be 5 MB or smaller");
        MainProblemMapper.TextOf("made-up.code").ShouldBeNull();
    }

    [Fact]
    public void Mapper_NullFailure_Throws()
    {
        Should.Throw<ArgumentNullException>(() => MainProblemMapper.MapCreate(null!, 0));
        Should.Throw<ArgumentNullException>(() => MainProblemMapper.ClassifyRead(null!));
    }

    [Theory]
    [Trait("AC", "FEAT-006/US-2/S2")]
    [InlineData("areaText", "areaText.unsafe-characters", "Area contains characters that are not allowed.")]
    [InlineData("description", "description.unsafe-characters", "Description contains characters that are not allowed.")]
    [InlineData("breed", "breed.unsafe-characters", "Breed contains characters that are not allowed.")]
    [InlineData("colour", "colour.unsafe-characters", "Colour contains characters that are not allowed.")]
    [InlineData("phone", "phone.unsafe-characters", "Phone number contains characters that are not allowed.")]
    public void MapCreateAndEdit_UnsafeCharacterCodes_AreTheFieldMessages(string field, string code, string text)
    {
        var failure = Failure(400, errors: new() { [field] = [code] });

        MainProblemMapper.MapCreate(failure, photoCount: 0).Fields[field].ShouldBe([text]);
        MainProblemMapper.MapEdit(failure, photoCount: 0).Fields[field].ShouldBe([text]);
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S3")]
    public void MapModeration_TryAgain_IsTheTryAgainText()
    {
        MainProblemMapper.MapModeration(Failure(409, "try-again")).ShouldBe(UiText.TryAgainInAMoment);
    }
}
