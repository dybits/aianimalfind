using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using AIAnimalFind.Contracts.Ai;
using Main.Domain.Listings;
using Main.Infrastructure.Storage;

namespace Main.Infrastructure.Outbox;

/// <summary>
/// Builds the listing state document (<see cref="ListingStateV1"/>, ADR-0016) from the current row of a listing. Pure: the same
/// listing and clock give the same document. Carries the public (about 300 m) point only and never the title, description, area,
/// breed or colour text, chip number, contact data or author id; a deleted listing becomes a tombstone without point, photos and author.
/// </summary>
internal static class ListingStateDocumentBuilder
{
    internal const string AuthorRefPrefix = "aianimalfind/ai-author/v1:";

    public static ListingStateV1 Build(Listing listing, DateTimeOffset now, string? traceParent)
    {
        ArgumentNullException.ThrowIfNull(listing);

        var version = VersionOf(listing.Version);

        if (listing.IsDeleted)
        {
            return new ListingStateV1
            {
                SchemaVersion = ListingStateV1.CurrentSchemaVersion,
                ListingId = listing.Id,
                Version = version,
                ChangedAt = now,
                Status = ListingStateV1.DeletedStatus,
            };
        }

        return new ListingStateV1
        {
            SchemaVersion = ListingStateV1.CurrentSchemaVersion,
            ListingId = listing.Id,
            Version = version,
            ChangedAt = now,
            Status = listing.Status.ToString(),
            StatusSince = StatusSince(listing),
            ListingType = listing.Type.ToString(),
            Species = listing.Species.ToString(),
            OccurredOn = listing.OccurredOn,
            PublicLocation = new ListingStatePointV1(listing.PublicLocation.Latitude, listing.PublicLocation.Longitude),
            AuthorRef = AuthorRef(listing.AuthorId),
            Photos = [.. listing.Photos
                .OrderBy(photo => photo.Position)
                .Select(photo => new ListingStatePhotoV1(photo.Id, photo.Position, BlobNames.Full(listing.Id, photo.Id)))],
            TraceParent = traceParent,
        };
    }

    /// <summary>The rowversion (eight bytes, big-endian, grows with every write to the database) as a number.</summary>
    public static long VersionOf(byte[] rowVersion)
    {
        ArgumentNullException.ThrowIfNull(rowVersion);

        return rowVersion.Length == sizeof(long)
            ? BinaryPrimitives.ReadInt64BigEndian(rowVersion)
            : throw new ArgumentException("A row version has eight bytes.", nameof(rowVersion));
    }

    /// <summary>Hex SHA-256 of the prefix and the author id (format <c>D</c>): stable and not an id itself.</summary>
    public static string AuthorRef(Guid authorId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(AuthorRefPrefix + authorId.ToString("D"))));

    private static DateTimeOffset StatusSince(Listing listing) => listing.Status switch
    {
        ListingStatus.Closed => listing.ClosedAt ?? listing.UpdatedAt,
        ListingStatus.Removed => listing.RemovedAt ?? listing.UpdatedAt,
        _ => listing.UpdatedAt,
    };
}
