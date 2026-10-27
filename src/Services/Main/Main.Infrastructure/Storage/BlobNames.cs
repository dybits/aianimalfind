using Main.Application.Abstractions;

namespace Main.Infrastructure.Storage;

/// <summary>
/// The only place that builds blob names: <c>listings/{listingId:N}/{photoId:N}/{full|thumb}.jpg</c>. The inputs are two GUIDs and an
/// enum, so no user text, file name or path segment can ever reach a blob name (ADR-0013).
/// </summary>
public static class BlobNames
{
    /// <summary>The folder of a listing, <c>listings/{listingId:N}/</c> (with the trailing slash, so a prefix match cannot hit another listing).</summary>
    public static string ListingFolder(Guid listingId) => $"listings/{listingId:N}/";

    public static string Full(Guid listingId, Guid photoId) => Name(listingId, photoId, PhotoSize.Full);

    public static string Thumb(Guid listingId, Guid photoId) => Name(listingId, photoId, PhotoSize.Thumb);

    public static string Name(Guid listingId, Guid photoId, PhotoSize size) => size switch
    {
        PhotoSize.Full => $"listings/{listingId:N}/{photoId:N}/full.jpg",
        PhotoSize.Thumb => $"listings/{listingId:N}/{photoId:N}/thumb.jpg",
        _ => throw new ArgumentOutOfRangeException(nameof(size), size, "Unknown photo size."),
    };
}
