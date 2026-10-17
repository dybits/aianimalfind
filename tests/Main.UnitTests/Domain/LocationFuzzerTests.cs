using Main.Domain.Listings;

namespace Main.UnitTests.Domain;

public sealed class LocationFuzzerTests
{
    private const double EarthRadiusMetres = 6_371_000d;

    [Fact]
    [Trait("AC", "FEAT-005/BR-4")]
    public void Snap_IsDeterministic()
    {
        var point = GeoPoint.Create(54.7234, 25.3321);

        LocationFuzzer.Snap(point).ShouldBe(LocationFuzzer.Snap(point));
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-4")]
    public void Snap_TwoPointsInTheSameCell_GiveTheSamePublicPoint()
    {
        var a = LocationFuzzer.Snap(GeoPoint.Create(54.723400, 25.332100));
        var b = LocationFuzzer.Snap(GeoPoint.Create(54.723410, 25.332110));

        a.ShouldBe(b);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S8")]
    public void Snap_FarApartPoints_GiveDifferentPublicPoints()
    {
        LocationFuzzer.Snap(GeoPoint.Create(54.7234, 25.3321)).ShouldNotBe(LocationFuzzer.Snap(GeoPoint.Create(54.8234, 25.3321)));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S8")]
    public void Snap_OffCentreInput_NeverEqualsTheExactPoint()
    {
        var exact = GeoPoint.Create(54.723456, 25.332187);

        LocationFuzzer.Snap(exact).ShouldNotBe(exact);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S8")]
    [InlineData(0, 0)]
    [InlineData(0, 179.99)]
    [InlineData(0, -179.99)]
    [InlineData(54.7234, 25.3321)]
    [InlineData(-33.8688, 151.2093)]
    [InlineData(60, 10.5)]
    [InlineData(-60, -70.25)]
    [InlineData(89.9, 12.3456)]
    [InlineData(-89.9, -45.6789)]
    [InlineData(90, 0)]
    [InlineData(-90, 180)]
    [InlineData(45, 180)]
    [InlineData(45, -180)]
    [InlineData(66.5, 179.99)]
    public void Snap_ErrorStaysUnderTwoHundredFifteenMetres(double latitude, double longitude)
    {
        var exact = GeoPoint.Create(latitude, longitude);

        var snapped = LocationFuzzer.Snap(exact);

        DistanceMetres(exact, snapped).ShouldBeLessThanOrEqualTo(215d);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S8")]
    public void Snap_OverAGridOfPoints_StaysInRangeAndWithinTheErrorBound()
    {
        for (var latitude = -89.95; latitude <= 89.95; latitude += 7.37)
        {
            for (var longitude = -179.99; longitude <= 179.99; longitude += 13.41)
            {
                var exact = GeoPoint.Create(Math.Round(latitude, 6), Math.Round(longitude, 6));

                var snapped = LocationFuzzer.Snap(exact);

                snapped.Latitude.ShouldBeInRange(-90d, 90d);
                snapped.Longitude.ShouldBeInRange(-180d, 180d);
                DistanceMetres(exact, snapped).ShouldBeLessThanOrEqualTo(215d);
            }
        }
    }

    [Fact]
    public void Snap_AcrossTheAntimeridian_WrapsTheLongitude()
    {
        var snapped = LocationFuzzer.Snap(GeoPoint.Create(10, 179.9999));

        snapped.Longitude.ShouldBeInRange(-180d, 180d);
        DistanceMetres(GeoPoint.Create(10, 179.9999), snapped).ShouldBeLessThanOrEqualTo(215d);
    }

    [Fact]
    public void Snap_ResultHasAtMostSixDecimals()
    {
        var snapped = LocationFuzzer.Snap(GeoPoint.Create(54.723456, 25.332187));

        // The result must itself be a valid point of the domain.
        GeoPoint.Create(snapped.Latitude, snapped.Longitude).ShouldBe(snapped);
    }

    private static double DistanceMetres(GeoPoint a, GeoPoint b)
    {
        var lat1 = a.Latitude * Math.PI / 180d;
        var lat2 = b.Latitude * Math.PI / 180d;
        var dLat = lat2 - lat1;
        var dLon = (b.Longitude - a.Longitude) * Math.PI / 180d;
        var h = (Math.Sin(dLat / 2) * Math.Sin(dLat / 2)) + (Math.Cos(lat1) * Math.Cos(lat2) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2));
        return 2 * EarthRadiusMetres * Math.Asin(Math.Min(1d, Math.Sqrt(h)));
    }
}
