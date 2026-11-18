namespace Main.Application.Listings.Matches;

/// <summary>
/// The distance band shown with a match: computed from the two <b>public</b> (about 300 m grid) points, never from exact ones. The values
/// are the constants of the AI contract (<c>MatchDistanceBands</c>); a unit test pins that they are equal.
/// </summary>
public static class DistanceBands
{
    public const string Under1Km = "Under1Km";
    public const string From1To5Km = "From1To5Km";
    public const string From5To20Km = "From5To20Km";
    public const string Over20Km = "Over20Km";

    /// <summary>Every band of the contract.</summary>
    public static readonly IReadOnlyList<string> All = [Under1Km, From1To5Km, From5To20Km, Over20Km];

    private const double EarthRadiusMetres = 6_371_008.8;

    /// <summary>The band of the great-circle distance: below 1 km, from 1 km up to 5 km, from 5 km up to 20 km, 20 km and more (the lower bound belongs to the next band).</summary>
    public static string Of(double latitudeA, double longitudeA, double latitudeB, double longitudeB) =>
        Of(HaversineMetres(latitudeA, longitudeA, latitudeB, longitudeB));

    /// <summary>The band of a distance in metres.</summary>
    public static string Of(double metres) => metres switch
    {
        < 1_000 => Under1Km,
        < 5_000 => From1To5Km,
        < 20_000 => From5To20Km,
        _ => Over20Km,
    };

    /// <summary>The great-circle distance in metres (haversine, mean earth radius).</summary>
    public static double HaversineMetres(double latitudeA, double longitudeA, double latitudeB, double longitudeB)
    {
        var phiA = ToRadians(latitudeA);
        var phiB = ToRadians(latitudeB);
        var dPhi = phiB - phiA;
        var dLambda = ToRadians(longitudeB - longitudeA);

        var h = Math.Pow(Math.Sin(dPhi / 2), 2) + (Math.Cos(phiA) * Math.Cos(phiB) * Math.Pow(Math.Sin(dLambda / 2), 2));
        return 2 * EarthRadiusMetres * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180;
}
