using AIAnimalFind.Web.Main;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>
/// FEAT-039 T3: "I only saw it" is the fourth pill of "Where is the animal now?" (value <c>Sighting</c>). The form turns it into the old flag, so what Main gets is exactly what the checkbox sent:
/// <c>sightingOnly=true</c> and no <c>whereNow</c>. The value <c>Sighting</c> never leaves Web.
/// </summary>
public sealed class SightingOnlyBindingTests
{
    private static ListingFormInput Found() => new()
    {
        Type = "Found",
        Species = "Cat",
        OccurredOn = "2026-10-13",
        AreaText = "Vilnius, Antakalnis",
        Latitude = "54.7234",
        Longitude = "25.3321",
    };

    [Theory]
    [Trait("AC", "FEAT-039/US-3")]
    [InlineData(false, null, false)]
    [InlineData(true, null, true)]
    [InlineData(false, "Sighting", true)]
    [InlineData(true, "Sighting", true)]
    [InlineData(true, "Shelter", true)]
    [InlineData(false, "Shelter", false)]
    [InlineData(false, "WithFinder", false)]
    [InlineData(false, "sighting", false)]
    public void SightingOnly_IsTheCheckboxOrThePill(bool checkbox, string? whereNow, bool expected)
    {
        var input = new ListingFormInput { SightingOnly = checkbox, WhereNow = whereNow };

        input.SightingOnly.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-3")]
    public void SightingOnly_TheOrderOfBindingDoesNotMatter()
    {
        var pillFirst = new ListingFormInput { WhereNow = "Sighting" };
        pillFirst.SightingOnly = false;
        var checkboxFirst = new ListingFormInput { SightingOnly = false };
        checkboxFirst.WhereNow = "Sighting";

        pillFirst.SightingOnly.ShouldBeTrue("a setter that runs later must not undo the pill");
        checkboxFirst.SightingOnly.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-3")]
    public void AnotherPillAfterASighting_GivesSightingOnlyFalse()
    {
        var input = Found();
        input.WhereNow = "Sighting";
        input.WhereNow = "Shelter";

        input.SightingOnly.ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-039/US-3")]
    [InlineData(true, null)]
    [InlineData(false, "Sighting")]
    [InlineData(true, "Sighting")]
    public void ToFields_ASighting_SendsTheFlagAndNeverWhereNowOrItsName(bool checkbox, string? whereNow)
    {
        var input = Found();
        input.SightingOnly = checkbox;
        input.WhereNow = whereNow;
        input.WhereNowName = "Vilnius city shelter";

        var fields = input.ToFields();

        fields["sightingOnly"].ShouldBe("true");
        fields.ShouldNotContainKey("whereNow");
        fields.ShouldNotContainKey("whereNowName");
        fields.Values.ShouldNotContain("Sighting");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-3")]
    public void ToFields_APill_SendsOnlyWhereNow_AndTheNameOnlyForAShelterOrAClinic()
    {
        var shelter = Found();
        shelter.WhereNow = "Shelter";
        shelter.WhereNowName = "Vilnius city shelter";
        var finder = Found();
        finder.WhereNow = "WithFinder";
        finder.WhereNowName = "typed and then changed";

        shelter.ToFields()["whereNow"].ShouldBe("Shelter");
        shelter.ToFields()["whereNowName"].ShouldBe("Vilnius city shelter");
        shelter.ToFields().ShouldNotContainKey("sightingOnly");
        finder.ToFields()["whereNow"].ShouldBe("WithFinder");
        finder.ToFields().ShouldNotContainKey("whereNowName");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-3")]
    public void ToFields_LostWithTheSightingPill_SendsNeitherOfThem()
    {
        var input = Found();
        input.Type = "Lost";
        input.WhereNow = "Sighting";

        var fields = input.ToFields();

        fields.ShouldNotContainKey("sightingOnly");
        fields.ShouldNotContainKey("whereNow");
        fields["type"].ShouldBe("Lost");
    }

    [Theory]
    [Trait("AC", "FEAT-039/US-3")]
    [InlineData("Found", true)]
    [InlineData("Lost", false)]
    public void ToEditFields_FollowsTheStoredType_AndNeverSendsTheValueSighting(string storedType, bool flag)
    {
        var input = Found();
        input.WhereNow = "Sighting";
        input.Version = "AAAAAAAAB9E=";

        var fields = input.ToEditFields(storedType == "Found");

        fields.ContainsKey("sightingOnly").ShouldBe(flag);
        fields.ShouldNotContainKey("whereNow");
        fields.ShouldNotContainKey("type");
        fields.Values.ShouldNotContain("Sighting");
        fields["version"].ShouldBe("AAAAAAAAB9E=");
    }
}
