using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using Microsoft.Extensions.Time.Testing;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>Where the found animal is now (FEAT-008 US-4): Web own check, the fields sent to Main, and the texts of the codes of Main.</summary>
public sealed class WhereNowLogicTests
{
    private static readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero));

    private static ListingFormInput Valid(string type = "Found", string? whereNow = "WithFinder", string? name = null, bool sighting = false) => new()
    {
        Type = type,
        Species = "Cat",
        OccurredOn = "2026-10-14",
        AreaText = "Vilnius, Antakalnis",
        Latitude = "54.7234",
        Longitude = "25.3321",
        RadiusMetres = "500",
        SightingOnly = sighting,
        WhereNow = whereNow,
        WhereNowName = name,
        Version = "AAAAAAAAB9E=",
    };

    private static ListingFormErrors Check(ListingFormInput input, int photos = 1) =>
        new ListingInputValidator(_time).Validate(input, [.. Enumerable.Repeat(1_000_000L, photos)]);

    private static ListingFormErrors CheckEdit(ListingFormInput input, bool isFound = true) =>
        new ListingInputValidator(_time).ValidateEdit(input, isFound, existingPhotos: 1, removedPhotos: 0, []);

    // ---- validator ----

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S1")]
    [Trait("AC", "FEAT-008/US-4/S2")]
    [InlineData("WithFinder", null)]
    [InlineData("Shelter", "Vilnius city shelter")]
    [InlineData("VetClinic", "Antakalnis vet clinic")]
    public void Validate_EachKind_IsAccepted(string kind, string? name)
    {
        Check(Valid(whereNow: kind, name: name)).Any.ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S1")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Garage")]
    [InlineData("shelter")]
    public void Validate_FoundWithoutAValidChoice_AsksToChoose(string? kind)
    {
        Check(Valid(whereNow: kind)).Fields["whereNow"].ShouldBe([UiText.WhereNowRequired]);
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S3")]
    [InlineData("VetClinic", null, "Enter the name of the clinic")]
    [InlineData("VetClinic", "   ", "Enter the name of the clinic")]
    [InlineData("Shelter", "", "Enter the name of the shelter")]
    public void Validate_ShelterOrClinicWithoutAName_NamesWhatIsMissing(string kind, string? name, string text)
    {
        Check(Valid(whereNow: kind, name: name)).Fields["whereNowName"].ShouldBe([text]);
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S3")]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void Validate_NameLength_IsTwoToOneHundred(int length, bool accepted)
    {
        var errors = Check(Valid(whereNow: "Shelter", name: new string('a', length)));

        errors.Fields.ContainsKey("whereNowName").ShouldBe(!accepted);
        if (!accepted)
        {
            errors.Fields["whereNowName"].ShouldBe([UiText.WhereNowNameLength]);
        }
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S7")]
    [InlineData("a‮b")]
    [InlineData("a​b")]
    [InlineData("two\nlines")]
    public void Validate_UnsafeName_IsRefused(string name)
    {
        Check(Valid(whereNow: "VetClinic", name: name)).Fields["whereNowName"].ShouldBe([UiText.WhereNowNameUnsafe]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S1")]
    public void Validate_WithFinder_IgnoresATypedName()
    {
        Check(Valid(whereNow: "WithFinder", name: "a‮")).Any.ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S4")]
    [InlineData("Found", true)]
    [InlineData("Lost", false)]
    public void Validate_SightingAndLost_AreNotAskedWhereNow(string type, bool sighting)
    {
        Check(Valid(type, whereNow: null, sighting: sighting), photos: type == "Found" ? 1 : 0).Any.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S5")]
    public void Validate_SightingWithoutAPhoto_SaysAddAtLeastOne()
    {
        Check(Valid(whereNow: null, sighting: true), photos: 0).Fields["photos"].ShouldBe(["Add at least 1 photo of the animal"]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S8")]
    public void ValidateEdit_FoundNeedsAChoiceAndALostListingDoesNot()
    {
        CheckEdit(Valid(whereNow: null)).Fields["whereNow"].ShouldBe([UiText.WhereNowRequired]);
        CheckEdit(Valid("Lost", whereNow: null), isFound: false).Any.ShouldBeFalse();
        CheckEdit(Valid(whereNow: null, sighting: true)).Any.ShouldBeFalse();
        CheckEdit(Valid(whereNow: "Shelter", name: "Vilnius city shelter")).Any.ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S6")]
    [InlineData("2026-10-16", "The date")]
    [InlineData("2025-10-01", "The date")]
    public void Validate_FutureAndTooOldDates_AreRefusedOnAFoundForm(string date, string startsWith)
    {
        var input = Valid();
        input.OccurredOn = date;

        var message = Check(input).Fields["occurredOn"].ShouldHaveSingleItem();

        message.ShouldStartWith(startsWith);
        message.ShouldBeOneOf(UiText.DateInFuture, UiText.DateTooOld);
    }

    // ---- fields sent to Main ----

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S2")]
    public void ToFields_Shelter_SendsKindAndTrimmedName()
    {
        var fields = Valid(whereNow: "Shelter", name: "  Vilnius city shelter ").ToFields();

        fields["whereNow"].ShouldBe("Shelter");
        fields["whereNowName"].ShouldBe("Vilnius city shelter");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S1")]
    public void ToFields_WithFinder_NeverSendsATypedName()
    {
        var fields = Valid(whereNow: "WithFinder", name: "My street 5").ToFields();

        fields["whereNow"].ShouldBe("WithFinder");
        fields.ContainsKey("whereNowName").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public void ToFields_SightingAndLost_NeverSendWhereNow()
    {
        var sighting = Valid(whereNow: "Shelter", name: "Vilnius city shelter", sighting: true).ToFields();
        var lost = Valid("Lost", whereNow: "Shelter", name: "Vilnius city shelter").ToFields();

        foreach (var fields in new[] { sighting, lost })
        {
            fields.ContainsKey("whereNow").ShouldBeFalse();
            fields.ContainsKey("whereNowName").ShouldBeFalse();
        }

        sighting["sightingOnly"].ShouldBe("true");
        lost.ContainsKey("sightingOnly").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S8")]
    public void ToEditFields_FollowsTheStoredTypeAndTheSightingFlag()
    {
        var input = Valid(whereNow: "VetClinic", name: "Antakalnis vet clinic");

        var found = input.ToEditFields(isFound: true);
        found["whereNow"].ShouldBe("VetClinic");
        found["whereNowName"].ShouldBe("Antakalnis vet clinic");
        found["version"].ShouldBe("AAAAAAAAB9E=");

        input.ToEditFields(isFound: false).ContainsKey("whereNow").ShouldBeFalse();
        input.SightingOnly = true;
        input.ToEditFields(isFound: true).ContainsKey("whereNow").ShouldBeFalse();
    }

    // ---- codes of Main ----

    private static MainFailure Failure(string field, string code) =>
        new(400, null, new Dictionary<string, string[]> { [field] = [code] }, null, null, null);

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S1")]
    [Trait("AC", "FEAT-008/US-4/S3")]
    [Trait("AC", "FEAT-008/US-4/S7")]
    [InlineData("whereNow", "whereNow.required", "Choose where the animal is now")]
    [InlineData("whereNow", "whereNow.invalid", "Choose where the animal is now")]
    [InlineData("whereNow", "whereNow.not-allowed", "Only a found animal in your care can have a place.")]
    [InlineData("whereNowName", "whereNowName.required", "Enter the name of the shelter or clinic")]
    [InlineData("whereNowName", "whereNowName.length", "The name must be 2 to 100 characters.")]
    [InlineData("whereNowName", "whereNowName.unsafe-characters", "The name contains characters that are not allowed.")]
    public void MapCreateAndEdit_WhereNowCodes_GetWebsOwnText(string field, string code, string text)
    {
        MainProblemMapper.MapCreate(Failure(field, code), 0).Fields[field].ShouldBe([text]);
        MainProblemMapper.MapEdit(Failure(field, code), 0).Fields[field].ShouldBe([text]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S3")]
    public void Map_AnUnknownWhereNowCode_GetsTheGenericFieldText_NotTheTextOfMain()
    {
        MainProblemMapper.MapCreate(Failure("whereNow", "whereNow.something-new"), 0).Fields["whereNow"].ShouldBe([UiText.FieldInvalid]);
    }
}
