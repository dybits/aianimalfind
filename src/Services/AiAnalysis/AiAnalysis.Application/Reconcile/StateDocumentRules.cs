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

        if (document.AuthorText is { } authorText && status == AiListingStatus.Active && document.Photos.Count >= 1 && !IsValidAuthorText(authorText))
        {
            return "invalid author text";
        }

        return null;
    }

    /// <summary>
    /// Whether the document puts the listing on hold (FEAT-017): only an Active listing can be held. A hold on a Closed, Removed or deleted document is
    /// ignored without an error (defence in depth: Main never writes one).
    /// </summary>
    public static bool AnalysisHoldOf(ListingStateV1 document)
    {
        ArgumentNullException.ThrowIfNull(document);

        return document.AnalysisHold == true && document.Status == nameof(AiListingStatus.Active);
    }

    /// <summary>
    /// The author text a document carries, as the domain value: only for an Active listing with at least one photo (BR-4, defence in depth),
    /// scrubbed again with the contract constants. <see langword="null"/> when there is none or nothing is left.
    /// </summary>
    public static AuthorText? AuthorTextOf(ListingStateV1 document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.AuthorText is not { } text
            || AnalysisHoldOf(document)
            || document.Status != nameof(AiListingStatus.Active)
            || document.Photos is not { Count: >= 1 })
        {
            return null;
        }

        var result = new AuthorText(
            AuthorTextScrubber.Scrub(text.Description, ListingStateAuthorTextV1.MaxDescriptionLength).Text,
            AuthorTextScrubber.Scrub(text.Breed, ListingStateAuthorTextV1.MaxBreedLength, keepLineBreaks: false).Text,
            AuthorTextScrubber.Scrub(text.Colour, ListingStateAuthorTextV1.MaxColourLength, keepLineBreaks: false).Text,
            text.Size switch
            {
                "Small" => AnimalSize.Small,
                "Medium" => AnimalSize.Medium,
                "Large" => AnimalSize.Large,
                _ => null,
            },
            text.Collar switch
            {
                "Yes" => CollarState.Yes,
                "No" => CollarState.No,
                _ => null,
            });

        return result.IsEmpty ? null : result;
    }

    private static bool IsValidAuthorText(ListingStateAuthorTextV1 text) =>
        IsValidText(text.Description, ListingStateAuthorTextV1.MaxDescriptionLength, allowLineBreaks: true)
        && IsValidText(text.Breed, ListingStateAuthorTextV1.MaxBreedLength, allowLineBreaks: false)
        && IsValidText(text.Colour, ListingStateAuthorTextV1.MaxColourLength, allowLineBreaks: false)
        && (text.Size is null || ListingStateAuthorTextV1.Sizes.Contains(text.Size, StringComparer.Ordinal))
        && (text.Collar is null || ListingStateAuthorTextV1.Collars.Contains(text.Collar, StringComparer.Ordinal));

    // Length, no control or format characters (a line break only where allowed) and no lone surrogates. Never returns or logs the text.
    private static bool IsValidText(string? value, int maxLength, bool allowLineBreaks)
    {
        if (value is null)
        {
            return true;
        }

        if (value.Length > maxLength)
        {
            return false;
        }

        for (var index = 0; index < value.Length; index++)
        {
            var c = value[index];
            if (char.IsHighSurrogate(c))
            {
                if (index + 1 >= value.Length || !char.IsLowSurrogate(value[index + 1]))
                {
                    return false;
                }

                index++;
                continue;
            }

            if (char.IsLowSurrogate(c))
            {
                return false;
            }

            if (allowLineBreaks && (c == '\n' || c == '\r'))
            {
                continue;
            }

            var category = char.GetUnicodeCategory(c);
            if (category is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format)
            {
                return false;
            }
        }

        return true;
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
