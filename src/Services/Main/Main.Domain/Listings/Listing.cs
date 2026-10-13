namespace Main.Domain.Listings;

/// <summary>
/// The listing aggregate. PR 1 knows the create side (the factory enforces every creation rule); edit, close, reopen, delete and
/// moderation arrive with the features that need them, but the columns exist from the first migration (plan P3) and keep their
/// defaults until then. Reads do not load this class: they use projections (plan D1).
/// </summary>
public sealed class Listing
{
    /// <summary>The limits of the text fields.</summary>
    public const int MaxDescriptionLength = 2000;
    public const int MaxBreedLength = 60;
    public const int MaxColourLength = 100;

    /// <summary>The default limit of photos per listing (BR-7). The effective limit is configuration and is passed to <see cref="Create"/>.</summary>
    public const int DefaultMaxPhotos = 5;

    private readonly List<ListingPhoto> _photos = [];

    // For EF Core.
    private Listing()
    {
        AreaText = string.Empty;
        Title = string.Empty;
        Description = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid AuthorId { get; private set; }

    public ListingType Type { get; private set; }

    public Species Species { get; private set; }

    public ListingStatus Status { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public string Title { get; private set; }

    public string AreaText { get; private set; }

    /// <summary>The exact point. Author and staff only; the AI feature will use it inside its own database.</summary>
    public GeoPoint Location { get; private set; }

    /// <summary>The centre of the ~300 m grid cell of <see cref="Location"/>: the only point public queries and responses use (ADR-0015).</summary>
    public GeoPoint PublicLocation { get; private set; }

    public int RadiusMetres { get; private set; }

    public DateOnly OccurredOn { get; private set; }

    public string Description { get; private set; }

    public string? Breed { get; private set; }

    public string? Colour { get; private set; }

    public AnimalSize? Size { get; private set; }

    public CollarInfo Collar { get; private set; }

    /// <summary>The microchip number. Author and staff only (Gate 2 Q4); the public sees only that a chip exists.</summary>
    public string? ChipNumber { get; private set; }

    public bool SightingOnly { get; private set; }

    public bool ShowEmail { get; private set; }

    public string? ContactPhone { get; private set; }

    public CloseReason? CloseReason { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public string? RemovalReason { get; private set; }

    public DateTimeOffset? RemovedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>The SQL <c>rowversion</c>; the edit form round-trips it (PR 2).</summary>
    public byte[] Version { get; private set; } = [];

    public IReadOnlyList<ListingPhoto> Photos => _photos;

    /// <summary>
    /// Creates an Active listing. Rules: a Found listing needs at least one photo (BR-8); at most <paramref name="maxPhotos"/> photos;
    /// "sighting only" exists for Found listings only; the texts and numbers obey the value-object limits. The public location and the
    /// title are computed here, once.
    /// </summary>
    /// <exception cref="DomainException">A rule is violated.</exception>
    public static Listing Create(NewListing data, DateTimeOffset now, int maxPhotos = DefaultMaxPhotos)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(data.Photos);

        var area = Listings.AreaText.Create(data.AreaText);
        var radius = Radius.Create(data.RadiusMetres);
        var chip = Listings.ChipNumber.Normalize(data.ChipNumber);
        var description = data.Description?.Trim() ?? string.Empty;
        var breed = NullIfEmpty(data.Breed);
        var colour = NullIfEmpty(data.Colour);

        Require(description.Length <= MaxDescriptionLength, "description", DomainErrorCodes.DescriptionTooLong);
        Require(breed is null || breed.Length <= MaxBreedLength, "breed", DomainErrorCodes.BreedTooLong);
        Require(colour is null || colour.Length <= MaxColourLength, "colour", DomainErrorCodes.ColourTooLong);
        Require(data.Photos.Count <= maxPhotos, "photos", DomainErrorCodes.PhotosTooMany);
        Require(data.Type != ListingType.Found || data.Photos.Count >= 1, "photos", DomainErrorCodes.PhotosFoundNeedsOne);
        Require(!data.SightingOnly || data.Type == ListingType.Found, "sightingOnly", DomainErrorCodes.SightingOnlyNotFound);

        var listing = new Listing
        {
            Id = data.Id,
            AuthorId = data.AuthorId,
            Type = data.Type,
            Species = data.Species,
            Status = ListingStatus.Active,
            AreaText = area.Value,
            Title = ListingTitle.Create(data.Type, data.Species, area),
            Location = data.Location,
            PublicLocation = LocationFuzzer.Snap(data.Location),
            RadiusMetres = radius.Metres,
            OccurredOn = data.OccurredOn,
            Description = description,
            Breed = breed,
            Colour = colour,
            Size = data.Size,
            Collar = data.Collar,
            ChipNumber = chip,
            SightingOnly = data.SightingOnly,
            CreatedAt = now,
            UpdatedAt = now,
        };

        for (var position = 0; position < data.Photos.Count; position++)
        {
            listing._photos.Add(new ListingPhoto(data.Photos[position], data.Id, position, now));
        }

        return listing;
    }

    private static string? NullIfEmpty(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static void Require(bool condition, string field, string code)
    {
        if (!condition)
        {
            throw new DomainException(field, code);
        }
    }
}
