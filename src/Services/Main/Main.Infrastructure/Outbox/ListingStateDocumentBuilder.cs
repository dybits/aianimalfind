using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using AIAnimalFind.Contracts.Ai;
using Main.Domain.Listings;
using Main.Infrastructure.Storage;

namespace Main.Infrastructure.Outbox;

/// <summary>
/// Builds the listing state document (<see cref="ListingStateV1"/>, ADR-0016) from the current row of a listing. Pure: the same
/// listing and clock give the same document. Carries the public (about 300 m) point only and never the title, area, chip number,
/// contact data or author id. The description, breed, colour, size and collar travel only for an Active listing with a photo, and only after
/// <see cref="AuthorTextScrubber"/> removed e-mails, phone numbers, links and handles (ADR-0026); a deleted listing becomes a tombstone
/// without point, photos, author and text.
/// </summary>
internal static class ListingStateDocumentBuilder
{
    internal const string AuthorRefPrefix = "aianimalfind/ai-author/v1:";

    public static ListingStateV1 Build(Listing listing, DateTimeOffset now, string? traceParent) =>
        BuildWithReport(listing, now, traceParent).Document;

    /// <summary>
    /// The erasure tombstone of an erased listing (ADR-0038): <c>Deleted</c> at <see cref="ListingStateV1.ErasedVersion"/>, nothing else. The listing row
    /// no longer exists, so nothing is read; the document carries no personal data.
    /// </summary>
    public static ListingStateV1 BuildErased(Guid listingId, DateTimeOffset now) => new()
    {
        SchemaVersion = ListingStateV1.CurrentSchemaVersion,
        ListingId = listingId,
        Version = ListingStateV1.ErasedVersion,
        ChangedAt = now,
        Status = ListingStateV1.DeletedStatus,
    };

    /// <summary>
    /// The purge tombstone of a listing Main deleted for good (FEAT-028, ADR-0039): <c>Deleted</c> at <see cref="ListingStateV1.PurgedVersion"/>, nothing else. It is lower than the
    /// erasure tombstone, so an account erasure always outranks it. The listing row no longer exists, so nothing is read.
    /// </summary>
    public static ListingStateV1 BuildPurged(Guid listingId, DateTimeOffset now) => new()
    {
        SchemaVersion = ListingStateV1.CurrentSchemaVersion,
        ListingId = listingId,
        Version = ListingStateV1.PurgedVersion,
        ChangedAt = now,
        Status = ListingStateV1.DeletedStatus,
    };

    /// <summary>Builds the document and reports, as counts and field codes only, what happened to the author text.</summary>
    internal static (ListingStateV1 Document, AuthorTextReport Report) BuildWithReport(Listing listing, DateTimeOffset now, string? traceParent) =>
        BuildWithReport(listing, signalVersion: null, analysisHold: false, now, traceParent);

    /// <summary>
    /// The full form (FEAT-017, ADR-0027). <paramref name="signalVersion"/> is the version of the listing's signal row, if any: the document
    /// version is the larger of the two, so a signal makes the next document newer without touching the listing row. With
    /// <paramref name="analysisHold"/> (a live chip match) an Active listing carries <c>analysisHold: true</c> and no author text; any
    /// other status ignores the flag. The chip number, the key and the counterpart never appear.
    /// </summary>
    internal static (ListingStateV1 Document, AuthorTextReport Report) BuildWithReport(
        Listing listing,
        long? signalVersion,
        bool analysisHold,
        DateTimeOffset now,
        string? traceParent)
    {
        ArgumentNullException.ThrowIfNull(listing);

        var version = Math.Max(VersionOf(listing.Version), signalVersion ?? 0);

        if (listing.IsDeleted)
        {
            var tombstone = new ListingStateV1
            {
                SchemaVersion = ListingStateV1.CurrentSchemaVersion,
                ListingId = listing.Id,
                Version = version,
                ChangedAt = now,
                Status = ListingStateV1.DeletedStatus,
            };
            return (tombstone, AuthorTextReport.None);
        }

        var held = analysisHold && listing.Status == ListingStatus.Active;
        var (authorText, report) = !held && listing.Status == ListingStatus.Active && listing.Photos.Count >= 1
            ? AuthorTextOf(listing)
            : (null, AuthorTextReport.None);

        var document = new ListingStateV1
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
            AuthorText = authorText,
            AnalysisHold = held ? true : null,
            TraceParent = traceParent,
        };
        return (document, report);
    }

    private static (ListingStateAuthorTextV1? Text, AuthorTextReport Report) AuthorTextOf(Listing listing)
    {
        var sent = new List<string>();
        var empty = new List<string>();
        var removed = default(ScrubCounts);

        string? Clean(string field, string? value, int maxLength, bool keepLineBreaks)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var result = AuthorTextScrubber.Scrub(value, maxLength, keepLineBreaks);
            removed += result.Counts;
            if (result.Text is null)
            {
                empty.Add(field);
                return null;
            }

            sent.Add(field);
            return result.Text;
        }

        var description = Clean(AuthorTextReport.Description, listing.Description, ListingStateAuthorTextV1.MaxDescriptionLength, keepLineBreaks: true);
        var breed = Clean(AuthorTextReport.Breed, listing.Breed, ListingStateAuthorTextV1.MaxBreedLength, keepLineBreaks: false);
        var colour = Clean(AuthorTextReport.Colour, listing.Colour, ListingStateAuthorTextV1.MaxColourLength, keepLineBreaks: false);
        var size = listing.Size?.ToString();
        if (size is not null)
        {
            sent.Add(AuthorTextReport.Size);
        }

        var collar = listing.Collar is CollarInfo.Yes or CollarInfo.No ? listing.Collar.ToString() : null;
        if (collar is not null)
        {
            sent.Add(AuthorTextReport.Collar);
        }

        var report = new AuthorTextReport(sent.Count, sent, empty, removed);
        if (sent.Count == 0)
        {
            return (null, report);
        }

        return (new ListingStateAuthorTextV1 { Description = description, Breed = breed, Colour = colour, Size = size, Collar = collar }, report);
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
