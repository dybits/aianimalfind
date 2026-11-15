namespace AiAnalysis.Domain;

/// <summary>A WGS 84 point (the public, about 300 m grid point of a listing - the AI side never holds the exact one, ADR-0018).</summary>
/// <param name="Latitude">Degrees north, -90 to 90.</param>
/// <param name="Longitude">Degrees east, -180 to 180.</param>
public readonly record struct GeoPoint(double Latitude, double Longitude);

/// <summary>What the AI service keeps of one listing (<c>ai.Listings</c>): only what matching and the analysis need.</summary>
public sealed class AiListing
{
    /// <summary>How long the data of a Closed or Removed listing is kept before it is purged (US-5).</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    private readonly List<AiPhoto> _photos = [];

    // For EF Core.
    private AiListing()
    {
        AuthorRef = [];
    }

    private AiListing(Guid listingId)
    {
        ListingId = listingId;
        AuthorRef = [];
    }

    /// <summary>Main's listing id (client-assigned key).</summary>
    public Guid ListingId { get; private set; }

    /// <summary>The <c>version</c> of the newest state document applied; an older or equal document is ignored.</summary>
    public long SourceVersion { get; private set; }

    public AiListingStatus Status { get; private set; }

    public ListingKind ListingType { get; private set; }

    public SpeciesKind Species { get; private set; }

    public DateOnly OccurredOn { get; private set; }

    /// <summary>The public point.</summary>
    public GeoPoint Location { get; private set; }

    /// <summary>The 32-byte author reference (SHA-256 hash); counts per author without knowing who it is.</summary>
    public byte[] AuthorRef { get; private set; }

    /// <summary>Since when the listing has its status.</summary>
    public DateTimeOffset StatusSince { get; private set; }

    /// <summary>When the data of a Closed or Removed listing is purged; <see langword="null"/> for an Active listing.</summary>
    public DateTimeOffset? PurgeAfter { get; private set; }

    public AnalysisState AnalysisState { get; private set; }

    public ListingNotice Notice { get; private set; }

    public IReadOnlyList<AiPhoto> Photos => _photos;

    /// <summary>The merged traits, when at least one usable photo exists.</summary>
    public ListingTraits? Traits { get; private set; }

    /// <summary>The embedding of the merged traits, when it exists.</summary>
    public ListingEmbedding? Embedding { get; private set; }

    public ListingWork? Work { get; private set; }

    /// <summary>The photos in gallery order.</summary>
    public IEnumerable<AiPhoto> OrderedPhotos => _photos.OrderBy(photo => photo.Position);

    /// <summary>Creates the row of a listing the AI service sees for the first time.</summary>
    public static AiListing Create(Guid listingId) => new(listingId);

    /// <summary>
    /// Takes over the fields of a newer state document. A Closed or Removed listing gets <see cref="PurgeAfter"/> thirty days after the
    /// status began; an Active one has none.
    /// </summary>
    public void ApplyState(
        long version,
        AiListingStatus status,
        DateTimeOffset statusSince,
        ListingKind listingType,
        SpeciesKind species,
        DateOnly occurredOn,
        GeoPoint location,
        byte[] authorRef)
    {
        ArgumentNullException.ThrowIfNull(authorRef);

        SourceVersion = version;
        Status = status;
        StatusSince = statusSince;
        ListingType = listingType;
        Species = species;
        OccurredOn = occurredOn;
        Location = location;
        AuthorRef = authorRef;
        PurgeAfter = status == AiListingStatus.Active ? null : statusSince + Retention;
    }

    /// <summary>
    /// Makes the photo rows equal to the document's list: photos that are gone are removed (with their steps), new ones start
    /// <see cref="PhotoState.Pending"/>, kept ones take the new position.
    /// </summary>
    /// <returns>The removed and the added photos, and whether the order changed; any of the three means the photo set changed (a new cycle).</returns>
    public PhotoSyncResult SyncPhotos(IReadOnlyList<(Guid PhotoId, int Position)> incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);

        var incomingIds = incoming.Select(photo => photo.PhotoId).ToHashSet();
        var removed = _photos.Where(photo => !incomingIds.Contains(photo.PhotoId)).ToList();
        foreach (var photo in removed)
        {
            _photos.Remove(photo);
        }

        var added = new List<AiPhoto>();
        var reordered = false;
        foreach (var (photoId, position) in incoming)
        {
            var existing = _photos.FirstOrDefault(photo => photo.PhotoId == photoId);
            if (existing is null)
            {
                var created = new AiPhoto(photoId, ListingId, position);
                _photos.Add(created);
                added.Add(created);
            }
            else
            {
                reordered |= existing.Position != position;
                existing.MoveTo(position);
            }
        }

        return new PhotoSyncResult([.. removed], added, reordered);
    }

    /// <summary>Stores the merged traits; the existing row is updated in place.</summary>
    public void SetTraits(MergedTraits merged, byte[] traitsHash, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(merged);
        ArgumentNullException.ThrowIfNull(traitsHash);

        if (Traits is null)
        {
            Traits = new ListingTraits(ListingId, merged, traitsHash, now);
        }
        else
        {
            Traits.Apply(merged, traitsHash, now);
        }
    }

    /// <summary>Stores the embedding; the existing row is updated in place.</summary>
    public void SetEmbedding(string modelId, float[] vector, byte[] traitsHash, DateTimeOffset now)
    {
        if (Embedding is null)
        {
            Embedding = new ListingEmbedding(ListingId, modelId, vector, traitsHash, now);
        }
        else
        {
            Embedding.Update(modelId, vector, traitsHash, now);
        }
    }

    /// <summary>Makes sure the work row exists (the lease and the cycle counter live there).</summary>
    public ListingWork EnsureWork() => Work ??= new ListingWork(ListingId);

    /// <summary>Deletes the merged traits and the embedding (no usable photo is left).</summary>
    public void ClearAnalysis()
    {
        Traits = null;
        Embedding = null;
    }

    /// <summary>Sets what the author is told.</summary>
    public void SetAnalysisState(AnalysisState state, ListingNotice notice)
    {
        AnalysisState = state;
        Notice = notice;
    }
}

/// <summary>The outcome of <see cref="AiListing.SyncPhotos"/>.</summary>
/// <param name="Removed">The removed photo rows.</param>
/// <param name="Added">The new photo rows.</param>
/// <param name="Reordered">True when a kept photo moved to another position.</param>
public sealed record PhotoSyncResult(IReadOnlyList<AiPhoto> Removed, IReadOnlyList<AiPhoto> Added, bool Reordered = false)
{
    /// <summary>True when the photos were added, removed or reordered.</summary>
    public bool Changed => Removed.Count > 0 || Added.Count > 0 || Reordered;
}
