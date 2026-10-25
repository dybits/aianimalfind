using AIAnimalFind.Web.Main;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>The ready search address of a suggestion of the address search without JavaScript (FEAT-008 US-3).</summary>
public sealed class SearchPlaceLinkTests
{
    [Fact]
    [Trait("AC", "FEAT-008/US-3/S6")]
    public void PlaceLink_KeepsTheFilters_RoundsThePointToThreeDecimals_UsesTenKmAndSortsByDistance()
    {
        var request = new SearchListingsRequest(Type: "Lost", Species: "Dog", From: new DateOnly(2026, 10, 1), Text: "brown collar", Page: 4);

        var link = request.PlaceLink(54.68569, 25.28628);

        link.ShouldBe("/listings?type=Lost&species=Dog&from=2026-10-01&q=brown%20collar&lat=54.686&lon=25.286&radiusKm=10&sort=distance&page=1");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S6")]
    public void PlaceLink_KeepsTheCurrentRadius_AndReplacesAnOldPointAndSort()
    {
        var request = new SearchListingsRequest(Latitude: 1.2345, Longitude: 2.3456, RadiusKm: 5, Sort: "newest");

        request.PlaceLink(54.7, 25.3).ShouldBe("/listings?lat=54.7&lon=25.3&radiusKm=5&sort=distance&page=1");
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-3/S6")]
    [InlineData(-0.0004, -0.0004, "lat=0&lon=0")]
    [InlineData(-33.8688, 151.2093, "lat=-33.869&lon=151.209")]
    [InlineData(90, -180, "lat=90&lon=-180")]
    public void PlaceLink_FormatsTheNumbersWithADotAndNoNegativeZero(double latitude, double longitude, string expected)
    {
        new SearchListingsRequest().PlaceLink(latitude, longitude).ShouldContain(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S6")]
    public void PlaceLink_HasNoRoomForAnAddress_OnlyTheKnownParameters()
    {
        var link = new SearchListingsRequest().PlaceLink(54.68569, 25.28628);

        var names = link["/listings?".Length..].Split('&').Select(part => part.Split('=')[0]).ToArray();
        names.ShouldBe(["lat", "lon", "radiusKm", "sort", "page"]);
    }
}
