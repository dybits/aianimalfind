using System.Text.Json;
using AIAnimalFind.Contracts.Ai;
using Main.Application.Listings.Matches;
using Main.Domain.Listings;

namespace Main.UnitTests.Application;

public sealed class DistanceBandsTests
{
    [Theory]
    [Trait("AC", "FEAT-017/US-4/S1")]
    [InlineData(0, "Under1Km")]
    [InlineData(999, "Under1Km")]
    [InlineData(1000, "From1To5Km")]
    [InlineData(4999, "From1To5Km")]
    [InlineData(5000, "From5To20Km")]
    [InlineData(19999, "From5To20Km")]
    [InlineData(20000, "Over20Km")]
    [InlineData(100000, "Over20Km")]
    public void Of_Metres_BoundariesBelongToTheNextBand(double metres, string band)
    {
        DistanceBands.Of(metres).ShouldBe(band);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-4/S1")]
    public void Of_SamePoint_IsUnder1Km()
    {
        DistanceBands.Of(54.7, 25.3, 54.7, 25.3).ShouldBe("Under1Km");
        DistanceBands.HaversineMetres(54.7, 25.3, 54.7, 25.3).ShouldBe(0);
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-4/S1")]
    [InlineData(0.005, "Under1Km")]
    [InlineData(0.02, "From1To5Km")]
    [InlineData(0.1, "From5To20Km")]
    [InlineData(0.5, "Over20Km")]
    public void Of_TwoPoints_UsesTheGreatCircleDistance(double latitudeDelta, string band)
    {
        DistanceBands.Of(54.7, 25.3, 54.7 + latitudeDelta, 25.3).ShouldBe(band);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-4/S1")]
    public void HaversineMetres_OneDegreeOfLatitude_IsAbout111Km()
    {
        DistanceBands.HaversineMetres(0, 0, 1, 0).ShouldBe(111_195, 50);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S5")]
    public void Bands_AreTheContractConstants()
    {
        DistanceBands.Under1Km.ShouldBe(MatchDistanceBands.Under1Km);
        DistanceBands.From1To5Km.ShouldBe(MatchDistanceBands.From1To5Km);
        DistanceBands.From5To20Km.ShouldBe(MatchDistanceBands.From5To20Km);
        DistanceBands.Over20Km.ShouldBe(MatchDistanceBands.Over20Km);
        MatchReasons.SameMicrochip.ShouldBe(MatchReasonCodes.SameMicrochip);
        MatchAnalysisStates.Held.ShouldBe("Held");
    }
}

public sealed class MatchStateMapperTests
{
    // (document state, live chip match, readable) -> state the author sees. The table of architecture 7.6.6.
    [Theory]
    [Trait("AC", "FEAT-017/US-6/S1")]
    [InlineData(null, true, true, "NotStartedChipMatch")]
    [InlineData("Held", true, true, "NotStartedChipMatch")]
    [InlineData("Pending", true, true, "NotStartedChipMatch")]
    [InlineData("Analysing", true, true, "Analysing")]
    [InlineData("Analysed", true, true, "Analysed")]
    [InlineData("Unusable", true, true, "Unusable")]
    [InlineData("Failed", true, true, "Failed")]
    [InlineData("Disabled", true, true, "Disabled")]
    [InlineData("Held", false, true, "Pending")]
    [InlineData(null, false, true, "Pending")]
    [InlineData("Pending", false, true, "Pending")]
    [InlineData("Analysing", false, true, "Analysing")]
    [InlineData("Analysed", false, true, "Analysed")]
    [InlineData("Unusable", false, true, "Unusable")]
    [InlineData("Failed", false, true, "Failed")]
    [InlineData("Disabled", false, true, "Disabled")]
    [InlineData("SomethingNew", false, true, "Unavailable")]
    [InlineData("SomethingNew", true, true, "Unavailable")]
    [InlineData(null, false, false, "Unavailable")]
    [InlineData("Analysed", false, false, "Unavailable")]
    [InlineData("Held", true, false, "Unavailable")]
    public void Map_FullTable(string? documentState, bool chip, bool readable, string expected)
    {
        MatchStateMapper.Map(documentState, chip, readable, hasPhotos: true).ShouldBe(expected);
    }

    // FEAT-031 US-1: a listing without a photo is always NoPhoto, whatever the document, the chip match or the readability say.
    [Theory]
    [Trait("AC", "FEAT-031/US-1/S1")]
    [InlineData(null, false, true)]
    [InlineData("Held", false, true)]
    [InlineData("Pending", false, true)]
    [InlineData("Disabled", false, true)]
    [InlineData("Analysed", false, true)]
    [InlineData("Analysed", true, true)]
    [InlineData(null, true, true)]
    [InlineData(null, false, false)]
    [InlineData("Analysed", true, false)]
    public void Map_NoPhotos_IsAlwaysNoPhoto(string? documentState, bool chip, bool readable)
    {
        MatchStateMapper.Map(documentState, chip, readable, hasPhotos: false).ShouldBe("NoPhoto");
    }

    // The state is Main's own decision: a document that carries it is not trusted.
    [Theory]
    [Trait("AC", "FEAT-031/US-1/S1")]
    [InlineData(false)]
    [InlineData(true)]
    public void Map_DocumentCarryingNoPhoto_WithPhotos_IsUnavailable(bool chip)
    {
        MatchStateMapper.Map("NoPhoto", chip, true, hasPhotos: true).ShouldBe("Unavailable");
    }
}

public sealed class MatchViewsTests
{
    private static MatchCardView Card() => new(
        Guid.NewGuid(),
        MatchKind.Chip,
        "Found cat - Antakalnis",
        ListingType.Found,
        Species.Cat,
        new DateOnly(2026, 10, 14),
        "Antakalnis",
        null,
        100,
        "Under1Km",
        0,
        ["SameMicrochip"]);

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S2")]
    public void CardView_HasNoChipAuthorEmailPhoneOrExactPoint()
    {
        var names = typeof(MatchCardView).GetProperties().Select(p => p.Name.ToLowerInvariant());

        names.ShouldNotContain(n => n.Contains("chip") || n.Contains("author") || n.Contains("email") || n.Contains("phone") || n.Contains("exact") || n.Contains("latitude") || n.Contains("longitude"));
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S2")]
    public void Json_OfTheListView_ContainsOnlyPublicFields()
    {
        var view = new ListingMatchesView("Analysed", null, [Card()], 0, []);

        var json = JsonSerializer.Serialize(view);

        json.ShouldNotContain("authorId", Case.Insensitive);
        json.ShouldNotContain("email", Case.Insensitive);
        json.ShouldNotContain("exact", Case.Insensitive);
    }
}
