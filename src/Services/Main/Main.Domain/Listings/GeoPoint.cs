using System.Globalization;

namespace Main.Domain.Listings;

/// <summary>
/// A WGS 84 point: latitude -90..90, longitude -180..180, at most 6 decimals (about 0.1 m). The domain keeps plain numbers; the
/// infrastructure maps them to the <c>geography</c> column (X = longitude, Y = latitude).
/// </summary>
public readonly record struct GeoPoint
{
    internal const int MaxDecimals = 6;

    private GeoPoint(double latitude, double longitude)
    {
        Latitude = latitude;
        Longitude = longitude;
    }

    /// <summary>Degrees north (negative = south).</summary>
    public double Latitude { get; }

    /// <summary>Degrees east (negative = west).</summary>
    public double Longitude { get; }

    /// <summary>Creates a point or throws <see cref="DomainException"/> naming the offending coordinate.</summary>
    public static GeoPoint Create(double latitude, double longitude)
    {
        if (!TryValidate(latitude, longitude, out var field, out var code))
        {
            throw new DomainException(field!, code!);
        }

        return new GeoPoint(latitude, longitude);
    }

    /// <summary>Creates a point, or returns <see langword="false"/> with the field and code of the first violated rule.</summary>
    public static bool TryCreate(double latitude, double longitude, out GeoPoint point, out string? field, out string? code)
    {
        if (!TryValidate(latitude, longitude, out field, out code))
        {
            point = default;
            return false;
        }

        point = new GeoPoint(latitude, longitude);
        return true;
    }

    /// <summary>Rounds a computed coordinate pair to the supported precision (used by the fuzzer).</summary>
    internal static GeoPoint FromComputed(double latitude, double longitude) =>
        new(Math.Round(latitude, MaxDecimals), Math.Round(longitude, MaxDecimals));

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Latitude:0.######},{Longitude:0.######}");

    private static bool TryValidate(double latitude, double longitude, out string? field, out string? code)
    {
        field = null;
        code = null;

        if (!double.IsFinite(latitude) || latitude is < -90 or > 90)
        {
            (field, code) = ("latitude", DomainErrorCodes.LatitudeOutOfRange);
        }
        else if (!double.IsFinite(longitude) || longitude is < -180 or > 180)
        {
            (field, code) = ("longitude", DomainErrorCodes.LongitudeOutOfRange);
        }
        else if (!HasAtMostSixDecimals(latitude))
        {
            (field, code) = ("latitude", DomainErrorCodes.LatitudePrecision);
        }
        else if (!HasAtMostSixDecimals(longitude))
        {
            (field, code) = ("longitude", DomainErrorCodes.LongitudePrecision);
        }

        return field is null;
    }

    private static bool HasAtMostSixDecimals(double value)
    {
        // 54.123456 * 1e6 is 54123456.00000001 in binary floating point: compare against the nearest whole number with a tolerance far
        // below the smallest violation (a 7th decimal changes the scaled value by at least 0.1).
        var scaled = value * 1_000_000d;
        return Math.Abs(scaled - Math.Round(scaled)) < 0.001;
    }
}
