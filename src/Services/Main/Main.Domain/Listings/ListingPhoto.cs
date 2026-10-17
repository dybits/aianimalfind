namespace Main.Domain.Listings;

/// <summary>
/// One stored photo of a listing. The blob names are derived from <see cref="ListingId"/> and <see cref="Id"/> only (never stored, never
/// user-controlled); the original file name is not kept anywhere.
/// </summary>
public sealed class ListingPhoto
{
    // For EF Core.
    private ListingPhoto()
    {
    }

    internal ListingPhoto(NewListingPhoto data, Guid listingId, int position, DateTimeOffset now)
    {
        Id = data.Id;
        ListingId = listingId;
        Position = position;
        Width = data.Width;
        Height = data.Height;
        FullBytes = data.FullBytes;
        ThumbBytes = data.ThumbBytes;
        CreatedAt = now;
    }

    /// <summary>Closes the gap left by a removed photo.</summary>
    internal void MoveTo(int position) => Position = position;

    public Guid Id { get; private set; }

    public Guid ListingId { get; private set; }

    /// <summary>0-based position in the gallery; position 0 is the thumbnail of lists.</summary>
    public int Position { get; private set; }

    /// <summary>Pixel width of the stored full-size image.</summary>
    public int Width { get; private set; }

    /// <summary>Pixel height of the stored full-size image.</summary>
    public int Height { get; private set; }

    public int FullBytes { get; private set; }

    public int ThumbBytes { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}

/// <summary>The facts about a processed photo that the aggregate stores. The id is chosen before the upload (the blob name needs it).</summary>
public sealed record NewListingPhoto(Guid Id, int Width, int Height, int FullBytes, int ThumbBytes);
