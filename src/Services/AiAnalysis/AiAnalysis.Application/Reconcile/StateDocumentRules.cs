using System.Text.RegularExpressions;
using AiAnalysis.Domain;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.Application.Reconcile;

/// <summary>
/// The checks every state document passes before anything is stored (02-architecture 7.1): the blob name, the schema, the id, the
/// photo blob names (names only - no URL ever reaches a reader), the number of photos and the coordinates. A document that fails is
/// logged and ignored, never retried.
/// </summary>
public static partial class StateDocumentRules
{
    /// <summary>The most photos a listing has (BR-5).</summary>
    public const int MaxPhotos = 5;

    [GeneratedRegex(@"^[0-9a-f]{32}\.json$")]
    private static partial Regex StateBlobName();

    /// <summary>True for <c>{32 lowercase hex}.json</c>.</summary>
    public static bool IsStateBlobName(string? name) => name is not null && StateBlobName().IsMatch(name);

    /// <summary>The photo blob name Main stores: <c>listings/{listingId:N}/{photoId:N}/full.jpg</c>.</summary>
    public static string PhotoBlobName(Guid listingId, Guid photoId) => $"listings/{listingId:N}/{photoId:N}/full.jpg";

    /// <summary>Checks a document read from <paramref name="blobName"/>. Returns a reason (no content) or <see langword="null"/> when it is valid.</summary>
    public static string? Validate(ListingStateV1 document, string blobName)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.SchemaVersion != ListingStateV1.CurrentSchemaVersion)
        {
            return "unknown schema version";
        }

        if (document.ListingId == Guid.Empty || !string.Equals(blobName, document.ListingId.ToString("N") + ".json", StringComparison.Ordinal))
        {
            return "listing id does not match the blob name";
        }

        if (document.Version < 0)
        {
            return "negative version";
        }

        if (document.Status == ListingStateV1.DeletedStatus)
        {
            return null;
        }

        if (!Enum.TryParse<AiListingStatus>(document.Status, ignoreCase: false, out var status) || !Enum.IsDefined(status))
        {
            return "unknown status";
        }

        if (!Enum.TryParse<ListingKind>(document.ListingType, ignoreCase: false, out var kind) || !Enum.IsDefined(kind))
        {
            return "unknown listing type";
        }

        if (!Enum.TryParse<SpeciesKind>(document.Species, ignoreCase: false, out var species) || !Enum.IsDefined(species))
        {
            return "unknown species";
        }

        if (document.OccurredOn is null || document.StatusSince is null || document.PublicLocation is null || document.Photos is null)
        {
            return "a required field is missing";
        }

        if (!IsValidPoint(document.PublicLocation))
        {
            return "coordinates out of range";
        }

        if (!TryParseAuthorRef(document.AuthorRef, out _))
        {
            return "invalid author reference";
        }

        if (document.Photos.Count > MaxPhotos)
        {
            return "too many photos";
        }

        var ids = new HashSet<Guid>();
        var positions = new HashSet<int>();
        foreach (var photo in document.Photos)
        {
            if (photo.PhotoId == Guid.Empty
                || !ids.Add(photo.PhotoId)
                || photo.Position is < 0 or >= MaxPhotos
                || !positions.Add(photo.Position)
                || !string.Equals(photo.BlobName, PhotoBlobName(document.ListingId, photo.PhotoId), StringComparison.Ordinal))
            {
                return "invalid photo entry";
            }
        }

        return null;
    }

    /// <summary>Reads the 64-character hex author reference into its 32 bytes.</summary>
    public static bool TryParseAuthorRef(string? value, out byte[] bytes)
    {
        bytes = [];
        if (value is not { Length: 64 })
        {
            return false;
        }

        try
        {
            bytes = Convert.FromHexString(value);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool IsValidPoint(ListingStatePointV1 point) =>
        double.IsFinite(point.Latitude) && double.IsFinite(point.Longitude)
        && point.Latitude is >= -90 and <= 90 && point.Longitude is >= -180 and <= 180;
}
