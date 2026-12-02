namespace AIAnimalFind.Contracts.Ai;

/// <summary>
/// The current state of one listing as far as the AI service needs it (ADR-0016). Main writes it to the private blob
/// <c>listing-state/{listingId:N}.json</c> after every change that matters; the AI service reads the blob, never the event payload.
/// It is the full state, not a delta: the reader compares <see cref="Version"/> and ignores anything not newer.
/// <para>
/// A deleted listing is a tombstone: only <see cref="SchemaVersion"/>, <see cref="ListingId"/>, <see cref="Version"/>,
/// <see cref="ChangedAt"/> and <see cref="Status"/> (<c>Deleted</c>) are set; every other member is absent.
/// Never present: the exact location, title, area, chip number, e-mail, phone, author id. The author's text appears only in <see cref="AuthorText"/>,
/// only for an Active listing with a photo, only after cleaning.
/// </para>
/// </summary>
public sealed record ListingStateV1
{
    /// <summary>The only schema version that exists.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>The status value of a tombstone.</summary>
    public const string DeletedStatus = "Deleted";

    /// <summary>
    /// The version of an <b>erasure tombstone</b> (ADR-0038): a <c>Deleted</c> document with this version is final, written only by account erasure
    /// and carries no personal data (id, version, time, status only). No later document can be newer, so nothing supersedes it.
    /// </summary>
    public const long ErasedVersion = long.MaxValue;

    /// <summary>
    /// The version of a <b>listing purge tombstone</b> (ADR-0039): a <c>Deleted</c> document with this version is written once, after Main has hard-deleted a
    /// listing, and means "purge every AI datum of this listing without touching the author's call counters, then remove this document". It carries no
    /// personal data. It is lower than <see cref="ErasedVersion"/>, so an account-erasure tombstone always outranks it.
    /// </summary>
    public const long PurgedVersion = long.MaxValue - 1;

    /// <summary>The contract version; readers ignore any value other than <see cref="CurrentSchemaVersion"/>.</summary>
    public required int SchemaVersion { get; init; }

    /// <summary>The listing id (the blob name without <c>.json</c>, format <c>N</c>).</summary>
    public required Guid ListingId { get; init; }

    /// <summary>The listing's SQL <c>rowversion</c> as a number; a higher number is a newer state.</summary>
    public required long Version { get; init; }

    /// <summary>When Main built this document (UTC).</summary>
    public required DateTimeOffset ChangedAt { get; init; }

    /// <summary><c>Active</c>, <c>Closed</c>, <c>Removed</c> or <c>Deleted</c> (tombstone).</summary>
    public required string Status { get; init; }

    /// <summary>Since when the listing has this status (UTC). Absent in a tombstone.</summary>
    public DateTimeOffset? StatusSince { get; init; }

    /// <summary><c>Lost</c> or <c>Found</c>. Absent in a tombstone.</summary>
    public string? ListingType { get; init; }

    /// <summary><c>Dog</c>, <c>Cat</c>, <c>Bird</c> or <c>Other</c>. Absent in a tombstone.</summary>
    public string? Species { get; init; }

    /// <summary>The day the pet was lost or found. Absent in a tombstone.</summary>
    public DateOnly? OccurredOn { get; init; }

    /// <summary>The public (about 300 m grid) point, never the exact one (ADR-0015). Absent in a tombstone.</summary>
    public ListingStatePointV1? PublicLocation { get; init; }

    /// <summary>Hex SHA-256 of <c>"aianimalfind/ai-author/v1:" + author id</c>: lets the AI side count per author without knowing who it is. Absent in a tombstone.</summary>
    public string? AuthorRef { get; init; }

    /// <summary>The photos in gallery order (at most five). Absent in a tombstone.</summary>
    public IReadOnlyList<ListingStatePhotoV1>? Photos { get; init; }

    /// <summary>The author's description, breed, colour, size and collar after cleaning (ADR-0026). Absent when nothing is left, and in a tombstone.</summary>
    public ListingStateAuthorTextV1? AuthorText { get; init; }

    /// <summary>
    /// <see langword="true"/> while the listing has a live chip match (FEAT-017, ADR-0027); AiAnalysis then makes no new model or embedding call.
    /// Written only when <see langword="true"/> (absent otherwise), and the author text is omitted while it is set. It never carries the chip,
    /// a reason or the counterpart.
    /// </summary>
    public bool? AnalysisHold { get; init; }

    /// <summary>The W3C trace parent of the change that caused this document, so one trace spans upload and analysis. Optional.</summary>
    public string? TraceParent { get; init; }
}

/// <summary>A WGS 84 point.</summary>
/// <param name="Latitude">Degrees north, -90 to 90.</param>
/// <param name="Longitude">Degrees east, -180 to 180.</param>
public sealed record ListingStatePointV1(double Latitude, double Longitude);

/// <summary>One photo of a listing.</summary>
/// <param name="PhotoId">The photo id.</param>
/// <param name="Position">The zero-based gallery position.</param>
/// <param name="BlobName">The blob name of the full-size JPEG in the private <c>photos</c> container: <c>listings/{listingId:N}/{photoId:N}/full.jpg</c>.</param>
public sealed record ListingStatePhotoV1(Guid PhotoId, int Position, string BlobName);
