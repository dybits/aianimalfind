using Main.Domain.Listings;

namespace Main.UnitTests.Domain;

public sealed class ListingTitleTests
{
    [Theory]
    [Trait("AC", "FEAT-005/US-1/S1")]
    [InlineData(ListingType.Found, Species.Cat, "Vilnius, Antakalnis", "Found cat - Antakalnis")]
    [InlineData(ListingType.Lost, Species.Dog, "Kaunas", "Lost dog - Kaunas")]
    [InlineData(ListingType.Lost, Species.Bird, "Old Town, Vilnius, Lithuania", "Lost bird - Lithuania")]
    [InlineData(ListingType.Found, Species.Other, "Park, ", "Found animal - Park")]
    public void Create_UsesTypeSpeciesAndTheLastAreaSegment(ListingType type, Species species, string area, string expected)
    {
        ListingTitle.Create(type, species, AreaText.Create(area)).ShouldBe(expected);
    }

    [Fact]
    public void Create_NeverExceedsTheTitleLimit()
    {
        var area = AreaText.Create(new string('x', AreaText.MaxLength));

        ListingTitle.Create(ListingType.Found, Species.Cat, area).Length.ShouldBeLessThanOrEqualTo(ListingTitle.MaxLength);
    }

    [Fact]
    public void Create_UnknownEnumValues_Throw()
    {
        var area = AreaText.Create("Vilnius");

        Should.Throw<ArgumentOutOfRangeException>(() => ListingTitle.Create((ListingType)9, Species.Cat, area));
        Should.Throw<ArgumentOutOfRangeException>(() => ListingTitle.Create(ListingType.Lost, (Species)9, area));
    }
}
