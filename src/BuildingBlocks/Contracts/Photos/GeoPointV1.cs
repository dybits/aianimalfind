namespace AIAnimalFind.Contracts.Photos;

/// <summary>A WGS 84 point.</summary>
/// <param name="Latitude">Degrees north, -90 to 90.</param>
/// <param name="Longitude">Degrees east, -180 to 180.</param>
public sealed record GeoPointV1(double Latitude, double Longitude);
