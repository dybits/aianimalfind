using Main.Domain.Listings;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NetTopologySuite.Geometries;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>
/// Maps the domain's plain <see cref="GeoPoint"/> to the NetTopologySuite point of a <c>geography</c> column (plan D3): X = longitude,
/// Y = latitude, SRID 4326. The domain stays free of NetTopologySuite types.
/// </summary>
internal sealed class GeoPointConverter() : ValueConverter<GeoPoint, Point>(
    point => new Point(point.Longitude, point.Latitude) { SRID = SpatialReference.Wgs84 },
    stored => GeoPoint.FromComputed(stored.Y, stored.X))
{
}

/// <summary>The spatial reference system of every <c>geography</c> column of Main.</summary>
internal static class SpatialReference
{
    /// <summary>WGS 84 (GPS coordinates).</summary>
    public const int Wgs84 = 4326;
}
