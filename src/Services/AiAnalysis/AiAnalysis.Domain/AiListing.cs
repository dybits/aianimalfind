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

    /// <summary>
    /// True while Main's state document says the listing has a live chip match (<c>analysisHold</c>, FEAT-017, ADR-0027): the chain makes no
    /// model call, no context call and no embedding call and changes no trait; an existing embedding is kept.
    /// </summary>
    public bool AnalysisHeld { get; private set; }

    public IReadOnlyList<AiPhoto> Photos => _photos;

    /// <summary>The merged traits, when at least one usable photo exists.</summary>
    public ListingTraits? Traits { get; private set; }

    /// <summary>The embedding of the merged traits, when it exists.</summary>
    public ListingEmbedding? Embedding { get; private set; }

    public ListingWork? Work { get; private set; }

    // The cleaned author text (ADR-0026): five plain nullable columns. A non-Active document clears them. Never logged.
    public string? AuthorDescription { get; private set; }

    public string? AuthorBreed { get; private set; }

    public string? AuthorColour { get; private set; }

    public AnimalSize? AuthorSize { get; private set; }

    public CollarState? AuthorCollar { get; private set; }

    /// <summary>The author text as one value, or <see langword="null"/> when all five columns are empty. Not mapped.</summary>
    public AuthorText? AuthorText
    {
        get
        {
            var text = new AuthorText(AuthorDescription, AuthorBreed, AuthorColour, AuthorSize, AuthorCollar);
            return text.IsEmpty ? null : text;
        }
    }

    /// <summary>When a deferred or transiently failed context step is tried again; <see langword="null"/> when none is waiting.</summary>
    public DateTimeOffset? ContextDueAt { get; private set; }

    /// <summary>
    /// The context key for which the model has already given one invalid (schema-breaking) answer; <see langword="null"/> when none. The first
    /// invalid answer for a key is retried once later, a second one in a row is final (ADR-0026).
    /// </summary>
    public byte[]? ContextInvalidKey { get; private set; }

    /// <summary>The latest context-step result, when there is one.</summary>
    public ListingContext? Context { get; private set; }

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

    /// <summary>Takes over the cleaned author text; <see langword="null"/> (or an empty value) clears all five columns.</summary>
    public void ApplyAuthorText(AuthorText? text)
    {
        var value = text is { IsEmpty: false } ? text : null;
        AuthorDescription = value?.Description;
        AuthorBreed = value?.Breed;
        AuthorColour = value?.Colour;
        AuthorSize = value?.Size;
        AuthorCollar = value?.Collar;
    }

    /// <summary>Stores the context-step result and clears the due time; an existing row is updated in place.</summary>
    public void SetContext(byte[] contextKey, string promptVersion, string modelId, ContextOutcome outcome, string? authorFacts, StepUsage usage, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(contextKey);

        if (Context is null)
        {
            Context = new ListingContext(ListingId, contextKey, promptVersion, modelId, outcome, authorFacts, usage, now);
        }
        else
        {
            Context.Replace(contextKey, promptVersion, modelId, outcome, authorFacts, usage, now);
        }

        ContextDueAt = null;
        ContextInvalidKey = null;
    }

    /// <summary>Remembers one invalid answer for this key.</summary>
    public void MarkContextInvalid(byte[] contextKey)
    {
        ArgumentNullException.ThrowIfNull(contextKey);

        ContextInvalidKey = contextKey;
    }

    /// <summary>True when an invalid answer was already recorded for exactly this key.</summary>
    public bool HasInvalidAnswerFor(byte[] contextKey) => ContextInvalidKey is not null && ContextInvalidKey.AsSpan().SequenceEqual(contextKey);

    /// <summary>Waits with the context step until the given time (a cap, an outage or a transient failure).</summary>
    public void DeferContext(DateTimeOffset until) => ContextDueAt = until;

    /// <summary>Nothing waits for the context step any more.</summary>
    public void ClearContextDue() => ContextDueAt = null;

    /// <summary>Deletes the context row and the due time (the author text is gone).</summary>
    public void ClearContextRow()
    {
        Context = null;
        ContextDueAt = null;
        ContextInvalidKey = null;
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

    /// <summary>Deletes the merged traits, the embedding and the context result (no usable photo is left; ADR-0026).</summary>
    public void ClearAnalysis()
    {
        Traits = null;
        Embedding = null;
        ClearContextRow();
    }

    /// <summary>Takes over the hold flag of the newest state document.</summary>
    public void SetAnalysisHold(bool held) => AnalysisHeld = held;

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
