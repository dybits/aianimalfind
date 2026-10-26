using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using Microsoft.Extensions.Time.Testing;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>QA edge cases for FEAT-008 PR 3 (US-4) on the Web side: what the form sends and what Web refuses before Main is asked.</summary>
public sealed class QaPr3WebEdgeCaseTests
{
    private static readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero));

    private static ListingFormInput Input(string type, bool sighting, string? kind, string? name) => new()
    {
        Type = type,
        Species = "Cat",
        OccurredOn = "2026-10-14",
        AreaText = "Vilnius, Antakalnis",
        Latitude = "54.7234",
        Longitude = "25.3321",
        RadiusMetres = "500",
        SightingOnly = sighting,
        WhereNow = kind,
        WhereNowName = name,
        Version = "AAAAAAAAB9E=",
    };

    private static ListingFormErrors Check(ListingFormInput input, int photos = 1) =>
        new ListingInputValidator(_time).Validate(input, [.. Enumerable.Repeat(1_000_000L, photos)]);

    private static ListingFormErrors CheckEdit(ListingFormInput input, bool isFound, int existing, int removed, int added = 0) =>
        new ListingInputValidator(_time).ValidateEdit(input, isFound, existing, removed, [.. Enumerable.Repeat(1_000_000L, added)]);

    public static TheoryData<string, bool, string?, string?> Matrix()
    {
        var data = new TheoryData<string, bool, string?, string?>();
        foreach (var type in new[] { "Lost", "Found" })
        {
            foreach (var sighting in new[] { false, true })
            {
                foreach (var kind in new[] { null, "WithFinder", "Shelter", "VetClinic" })
                {
                    foreach (var name in new[] { null, "Vilnius city shelter" })
                    {
                        data.Add(type, sighting, kind, name);
                    }
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    [Trait("AC", "FEAT-008/US-4/S9")]
    [Trait("AC", "FEAT-008/US-4/S4")]
    [Trait("AC", "FEAT-008/US-4/S1")]
    public void ToFields_SendsWhereNowOnlyForAFoundThatIsNotASighting_AndANameOnlyForAShelterOrClinic(string type, bool sighting, string? kind, string? name)
    {
        var fields = Input(type, sighting, kind, name).ToFields();

        var carries = type == "Found" && !sighting && kind is not null;
        fields.ContainsKey("whereNow").ShouldBe(carries);
        fields.ContainsKey("whereNowName").ShouldBe(carries && kind is "Shelter" or "VetClinic" && name is not null);
        if (carries)
        {
            fields["whereNow"].ShouldBe(kind!);
        }

        fields.ContainsKey("sightingOnly").ShouldBe(type == "Found" && sighting);
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    [Trait("AC", "FEAT-008/US-4/S8")]
    public void ToEditFields_FollowsTheStoredTypeNotThePostedOne(string postedType, bool sighting, string? kind, string? name)
    {
        var input = Input(postedType, sighting, kind, name);

        foreach (var storedIsFound in new[] { true, false })
        {
            var fields = input.ToEditFields(storedIsFound);
            var carries = storedIsFound && !sighting && kind is not null;
            fields.ContainsKey("whereNow").ShouldBe(carries);
            if (!storedIsFound)
            {
                fields.ContainsKey("whereNowName").ShouldBeFalse();
                fields.ContainsKey("sightingOnly").ShouldBeFalse();
            }
        }
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S5")]
    [InlineData("Found", false, "WithFinder", 0, false)]
    [InlineData("Found", false, "WithFinder", 1, true)]
    [InlineData("Found", true, null, 0, false)]
    [InlineData("Found", true, null, 1, true)]
    [InlineData("Lost", false, null, 0, true)]
    public void Validate_PhotoMinimum_FoundAndSighting(string type, bool sighting, string? kind, int photos, bool valid)
    {
        var errors = Check(Input(type, sighting, kind, null), photos);

        (errors.First("photos") is null).ShouldBe(valid);
        if (!valid)
        {
            errors.Fields["photos"].ShouldBe(["Add at least 1 photo of the animal"]);
        }
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S5")]
    [InlineData(false, 1, 1, 0, false)]
    [InlineData(false, 1, 1, 1, true)]
    [InlineData(true, 1, 1, 0, false)]
    [InlineData(true, 1, 1, 1, true)]
    [InlineData(true, 2, 1, 0, true)]
    [InlineData(true, 0, 0, 0, false)]
    public void ValidateEdit_FoundAndSighting_KeepAtLeastOnePhoto(bool sighting, int existing, int removed, int added, bool valid)
    {
        var errors = CheckEdit(Input("Found", sighting, sighting ? null : "WithFinder", null), isFound: true, existing, removed, added);

        (errors.First("photos") is null).ShouldBe(valid);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S5")]
    public void ValidateEdit_ALostListing_NeedsNoPhoto()
    {
        CheckEdit(Input("Lost", false, null, null), isFound: false, existing: 0, removed: 0).First("photos").ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S2")]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void Validate_NameBoundaries_ForShelterAndClinic(int length, bool valid)
    {
        foreach (var kind in new[] { "Shelter", "VetClinic" })
        {
            var errors = Check(Input("Found", false, kind, new string('n', length)));

            (errors.First("whereNowName") is null).ShouldBe(valid, kind);
        }
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S2")]
    [InlineData("  ab  ", true)]
    [InlineData("  ab", true)]
    [InlineData("a", false)]
    [InlineData("   ", false)]
    public void Validate_NameIsTrimmedBeforeTheLengthIsCounted(string name, bool valid)
    {
        (Check(Input("Found", false, "Shelter", name)).First("whereNowName") is null).ShouldBe(valid);
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S7")]
    [InlineData("shelter‮evil")]
    [InlineData("shel​ter")]
    [InlineData("shel⁦ter")]
    [InlineData("shel\nter")]
    [InlineData("shel\tter")]
    [InlineData("shel\u0000ter")]
    public void Validate_UnsafeName_IsRefusedOnTheNameField_ForBothKinds(string name)
    {
        foreach (var kind in new[] { "Shelter", "VetClinic" })
        {
            Check(Input("Found", false, kind, name)).First("whereNowName").ShouldNotBeNull();
        }
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S1")]
    [InlineData("My street 5, Vilnius")]
    [InlineData("‮evil")]
    [InlineData("a")]
    public void WithFinder_IgnoresWhateverIsTypedInTheNameField_AndSendsNothing(string name)
    {
        var input = Input("Found", false, "WithFinder", name);

        Check(input).First("whereNowName").ShouldBeNull();
        input.ToFields().ContainsKey("whereNowName").ShouldBeFalse();
        input.ToEditFields(isFound: true).ContainsKey("whereNowName").ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S3")]
    [InlineData("Shelter", "Enter the name of the shelter")]
    [InlineData("VetClinic", "Enter the name of the clinic")]
    public void Validate_MissingName_SaysWhichPlaceIsMeant(string kind, string text)
    {
        Check(Input("Found", false, kind, null)).Fields["whereNowName"].ShouldBe([text]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public void Validate_SightingWithAStaleWhereNowValueInTheForm_IsNotAskedAndNotRefused()
    {
        var errors = Check(Input("Found", true, "Shelter", "x"));

        errors.First("whereNow").ShouldBeNull();
        errors.First("whereNowName").ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S8")]
    public void ValidateEdit_TogglingTheSightingOff_AsksForAChoice_AndOnKeepsItHidden()
    {
        CheckEdit(Input("Found", false, null, null), isFound: true, existing: 1, removed: 0).First("whereNow").ShouldNotBeNull();
        CheckEdit(Input("Found", true, null, null), isFound: true, existing: 1, removed: 0).First("whereNow").ShouldBeNull();
    }
}
