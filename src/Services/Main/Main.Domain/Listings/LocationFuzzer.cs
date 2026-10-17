namespace Main.Domain.Listings;

/// <summary>
/// Computes the public approximate location of a listing (ADR-0015): the centre of the roughly 300 m grid cell that contains the
/// exact point. Deterministic (the same cell always gives the same point, so repeated requests cannot average the error away) and
/// pure. The error is at most about 215 m. Public responses, distance filtering and distance sorting use only this point.
/// </summary>
public static class LocationFuzzer
{
    /// <summary>The side of a grid cell in metres.</summary>
    public const double CellMetres = 300d;

    private const double MetresPerDegreeLatitude = 111_320d;
    private const double LatitudeStep = CellMetres / MetresPerDegreeLatitude;

    // The centre of the northernmost cell would lie beyond the pole without this clamp.
    private const double MaxCentreLatitude = 90d - (LatitudeStep / 2d);

    // Near the poles a degree of longitude shrinks to nothing; the cell width is computed with at most this much shrinking (89 degrees).
    private static readonly double _minLongitudeScale = Math.Cos(89d * Math.PI / 180d);

    public static GeoPoint Snap(GeoPoint exact)
    {
        var latitudeIndex = Math.Floor(exact.Latitude / LatitudeStep);
        var centreLatitude = Math.Clamp((latitudeIndex + 0.5) * LatitudeStep, -MaxCentreLatitude, MaxCentreLatitude);

        var scale = Math.Max(Math.Cos(centreLatitude * Math.PI / 180d), _minLongitudeScale);
        var longitudeStep = CellMetres / (MetresPerDegreeLatitude * scale);
        var longitudeIndex = Math.Floor(exact.Longitude / longitudeStep);
        var centreLongitude = Wrap((longitudeIndex + 0.5) * longitudeStep);

        return GeoPoint.FromComputed(centreLatitude, centreLongitude);
    }

    /// <summary>Brings a longitude that left the range through the antimeridian back into -180..180.</summary>
    private static double Wrap(double longitude)
    {
        if (longitude > 180d)
        {
            return longitude - 360d;
        }

        return longitude < -180d ? longitude + 360d : longitude;
    }
}
