using Main.Domain.Moderation;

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

    /// <summary>When the current chip number was set (create, or an edit that changed it); <see langword="null"/> without a chip. Feeds the "new match" badge.</summary>
    public DateTimeOffset? ChipMatchSince { get; private set; }

    public bool SightingOnly { get; private set; }

    /// <summary>Where the animal is now: set for a Found listing that is not a sighting, otherwise <see langword="null"/> (US-4).</summary>
    public WhereNowKind? WhereNow { get; private set; }

    /// <summary>The public name of the shelter or clinic; only with <see cref="WhereNowKind.Shelter"/> or <see cref="WhereNowKind.VetClinic"/>.</summary>
    public string? WhereNowName { get; private set; }

    public CloseReason? CloseReason { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>
    /// When the retention job deletes this Closed listing (<see cref="ListingRetention.DueDateFor"/>): set by <see cref="Close"/>, cleared by <see cref="Reopen"/>,
    /// kept while Removed. <see langword="null"/> for an Active listing, and for a legacy Closed one until the retention job gives it a date (FEAT-028).
    /// </summary>
    public DateTimeOffset? RetentionDueAt { get; private set; }

    /// <summary>When the warning e-mail was sent (or failed for good); <see langword="null"/> until then. Only set together with <see cref="RetentionDueAt"/>.</summary>
    public DateTimeOffset? RetentionNoticeAt { get; private set; }

    /// <summary>The status (Active or Closed) the listing had when a moderator removed it; <see langword="null"/> for a listing removed before this was recorded, or one that is not Removed.</summary>
    public ListingStatus? StatusBeforeRemoval { get; private set; }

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
        var text = LineBreaks.ToLf(data.Description);
        var description = text?.Trim() ?? string.Empty;
        var breed = NullIfEmpty(data.Breed);
        var colour = NullIfEmpty(data.Colour);

        RequireSafeText(text, data.Breed, data.Colour);
        Require(description.Length <= MaxDescriptionLength, "description", DomainErrorCodes.DescriptionTooLong);
        Require(breed is null || breed.Length <= MaxBreedLength, "breed", DomainErrorCodes.BreedTooLong);
        Require(colour is null || colour.Length <= MaxColourLength, "colour", DomainErrorCodes.ColourTooLong);
        Require(data.Photos.Count <= maxPhotos, "photos", DomainErrorCodes.PhotosTooMany);
        Require(data.Type != ListingType.Found || data.Photos.Count >= 1, "photos", DomainErrorCodes.PhotosFoundNeedsOne);
        Require(!data.SightingOnly || data.Type == ListingType.Found, "sightingOnly", DomainErrorCodes.SightingOnlyNotFound);
        var whereNow = Listings.WhereNow.Resolve(data.Type, data.SightingOnly, data.WhereNow, data.WhereNowName);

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
            ChipMatchSince = chip is null ? null : now,
            SightingOnly = data.SightingOnly,
            WhereNow = whereNow.Kind,
            WhereNowName = whereNow.Name,
            CreatedAt = now,
            UpdatedAt = now,
        };

        for (var position = 0; position < data.Photos.Count; position++)
        {
            listing._photos.Add(new ListingPhoto(data.Photos[position], data.Id, position, now));
        }

        return listing;
    }

    /// <summary>
    /// Replaces the editable fields (type and species stay), removes and adds photos, recomputes the title and the public location,
    /// and sets where the animal is now. Only an Active listing can be edited. The kept
    /// photos keep their order and close the gaps (positions 0 to 4; they only ever move down, which the unique position index allows
    /// when the updates are ordered); new photos follow the last one.
    /// </summary>
    /// <returns>The ids of the removed photos (their blobs are deleted by the caller after the change is saved).</returns>
    /// <exception cref="DomainException">A rule is violated, or the listing is not Active (<see cref="DomainErrorCodes.ListingNotEditable"/>).</exception>
    public IReadOnlyList<Guid> Edit(ListingEdit data, DateTimeOffset now, int maxPhotos = DefaultMaxPhotos)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(data.RemovePhotoIds);
        ArgumentNullException.ThrowIfNull(data.NewPhotos);

        Require(Status == ListingStatus.Active && !IsDeleted, "listing", DomainErrorCodes.ListingNotEditable);

        var area = Listings.AreaText.Create(data.AreaText);
        var radius = Radius.Create(data.RadiusMetres);
        var chip = Listings.ChipNumber.Normalize(data.ChipNumber);
        var text = LineBreaks.ToLf(data.Description);
        var description = text?.Trim() ?? string.Empty;
        var breed = NullIfEmpty(data.Breed);
        var colour = NullIfEmpty(data.Colour);

        RequireSafeText(text, data.Breed, data.Colour);
        Require(description.Length <= MaxDescriptionLength, "description", DomainErrorCodes.DescriptionTooLong);
        Require(breed is null || breed.Length <= MaxBreedLength, "breed", DomainErrorCodes.BreedTooLong);
        Require(colour is null || colour.Length <= MaxColourLength, "colour", DomainErrorCodes.ColourTooLong);
        Require(!data.SightingOnly || Type == ListingType.Found, "sightingOnly", DomainErrorCodes.SightingOnlyNotFound);
        var whereNow = Listings.WhereNow.Resolve(Type, data.SightingOnly, data.WhereNow, data.WhereNowName);

        var removeIds = data.RemovePhotoIds.Distinct().ToList();
        Require(removeIds.All(id => _photos.Any(photo => photo.Id == id)), "removePhotoIds", DomainErrorCodes.RemovePhotoIdsInvalid);

        var remaining = _photos.Count - removeIds.Count + data.NewPhotos.Count;
        Require(remaining <= maxPhotos, "photos", DomainErrorCodes.PhotosTooMany);
        Require(Type != ListingType.Found || remaining >= 1, "photos", DomainErrorCodes.PhotosFoundNeedsOne);

        // Every rule holds: from here on nothing throws, so the aggregate is never left half changed.
        AreaText = area.Value;
        Title = ListingTitle.Create(Type, Species, area);
        if (!Location.Equals(data.Location))
        {
            Location = data.Location;
            PublicLocation = LocationFuzzer.Snap(data.Location);
        }

        RadiusMetres = radius.Metres;
        OccurredOn = data.OccurredOn;
        Description = description;
        Breed = breed;
        Colour = colour;
        Size = data.Size;
        Collar = data.Collar;
        if (!string.Equals(ChipNumber, chip, StringComparison.Ordinal))
        {
            ChipMatchSince = chip is null ? null : now;
        }

        ChipNumber = chip;
        SightingOnly = data.SightingOnly;
        WhereNow = whereNow.Kind;
        WhereNowName = whereNow.Name;

        _photos.RemoveAll(photo => removeIds.Contains(photo.Id));
        var kept = _photos.OrderBy(photo => photo.Position).ToList();
        for (var position = 0; position < kept.Count; position++)
        {
            kept[position].MoveTo(position);
        }

        var next = kept.Count;
        foreach (var photo in data.NewPhotos)
        {
            _photos.Add(new ListingPhoto(photo, Id, next++, now));
        }

        UpdatedAt = now;
        return removeIds;
    }

    /// <summary>The matching key of this listing's chip (<see langword="null"/> without a chip or with one shorter than <paramref name="minLength"/>).</summary>
    public string? ChipKey(int minLength = Listings.ChipNumber.MinMatchKeyLength) => Listings.ChipNumber.MatchKeyOf(ChipNumber, minLength);

    /// <summary>Closes an Active listing with the author's reason.</summary>
    /// <exception cref="DomainException">The listing is not Active (<see cref="DomainErrorCodes.ListingNotActive"/>).</exception>
    public void Close(CloseReason reason, DateTimeOffset now)
    {
        Require(Status == ListingStatus.Active && !IsDeleted, "listing", DomainErrorCodes.ListingNotActive);
        Require(Enum.IsDefined(reason), "reason", DomainErrorCodes.ReasonInvalid);

        Status = ListingStatus.Closed;
        CloseReason = reason;
        ClosedAt = now;
        RetentionDueAt = ListingRetention.DueDateFor(now);
        RetentionNoticeAt = null;
        UpdatedAt = now;
    }

    /// <summary>Reopens a Closed listing. A Removed one stays removed: only a moderator restores it.</summary>
    /// <exception cref="DomainException">The listing is not Closed (<see cref="DomainErrorCodes.ListingNotClosed"/>).</exception>
    public void Reopen(DateTimeOffset now)
    {
        Require(Status == ListingStatus.Closed && !IsDeleted, "listing", DomainErrorCodes.ListingNotClosed);

        Status = ListingStatus.Active;
        CloseReason = null;
        ClosedAt = null;
        RetentionDueAt = null;
        RetentionNoticeAt = null;
        UpdatedAt = now;
    }

    /// <summary>
    /// A moderator removes an Active or Closed listing with a reason (US-7). The listing leaves every public view; its author still sees
    /// it with the reason. The close reason is kept for a restore.
    /// </summary>
    /// <exception cref="DomainException">The reason is empty or too long, or the listing is Removed or deleted (<see cref="DomainErrorCodes.ListingNotRemovable"/>).</exception>
    public void Remove(string? reason, DateTimeOffset now)
    {
        Require(!IsDeleted && Status is ListingStatus.Active or ListingStatus.Closed, "listing", DomainErrorCodes.ListingNotRemovable);
        var normalized = ModerationReason.Normalize(reason);

        StatusBeforeRemoval = Status;
        Status = ListingStatus.Removed;
        RemovalReason = normalized;
        RemovedAt = now;
        UpdatedAt = now;
    }

    /// <summary>
    /// Marks the listing as touched without changing its content, so the row version moves: a moderator action that leaves the listing
    /// as it is (dismissing reports) still conflicts with another action on the same listing. The time always moves forward.
    /// </summary>
    public void Touch(DateTimeOffset now) => UpdatedAt = now > UpdatedAt ? now : UpdatedAt.AddTicks(1);

    /// <summary>True when a restore would bring the listing back as Active, so the author's Active cap must be checked first.</summary>
    public bool RestoresAsActive => Status == ListingStatus.Removed && StatusBeforeRemoval == ListingStatus.Active;

    /// <summary>
    /// A moderator restores a Removed listing to what it was before the removal. An Active one stays Active unless the author's cap is
    /// full (<paramref name="activeLimitReached"/>), and one whose earlier status is unknown (removed before it was recorded) comes
    /// back Closed: both end Closed with no close reason, so the author can reopen it (Reopen enforces the cap). A Closed one keeps its
    /// close reason and time. The removal data is always cleared.
    /// </summary>
    /// <exception cref="DomainException">The listing is not Removed (<see cref="DomainErrorCodes.ListingNotRemoved"/>).</exception>
    public RestoreOutcome Restore(DateTimeOffset now, bool activeLimitReached)
    {
        Require(Status == ListingStatus.Removed && !IsDeleted, "listing", DomainErrorCodes.ListingNotRemoved);

        var capApplied = StatusBeforeRemoval == ListingStatus.Active && activeLimitReached;
        if (StatusBeforeRemoval == ListingStatus.Active && !capApplied)
        {
            Status = ListingStatus.Active;
            CloseReason = null;
            ClosedAt = null;
            RetentionDueAt = null;
            RetentionNoticeAt = null;
        }
        else
        {
            Status = ListingStatus.Closed;
            // A Closed listing (or a legacy row that may have been) keeps its close reason and time; otherwise the close time is now.
            ClosedAt ??= now;

            // The retention clock continues from the original close date, but never ends less than a week after the restore (FEAT-028, US-2).
            var floor = now + ListingRetention.RestoreFloor;
            var original = RetentionDueAt ?? ListingRetention.DueDateFor(ClosedAt.Value);
            RetentionDueAt = original > floor ? original : floor;
        }

        StatusBeforeRemoval = null;
        RemovalReason = null;
        RemovedAt = null;
        UpdatedAt = now;
        return new RestoreOutcome(Status, capApplied);
    }

    /// <summary>
    /// Soft delete: the listing is hidden everywhere and cannot come back. Deleting twice changes nothing.
    /// </summary>
    public void Delete(DateTimeOffset now)
    {
        if (IsDeleted)
        {
            return;
        }

        // A deleted listing keeps no chip number (privacy): it can neither match nor be found any more.
        ChipNumber = null;
        ChipMatchSince = null;
        IsDeleted = true;
        DeletedAt = now;
        UpdatedAt = now;
    }

    /// <summary>
    /// The retention warning e-mail was sent at <paramref name="sentAt"/>: the date moves to at least seven days after the mail, so the author always has the
    /// full lead time. Nothing changes unless the listing is Closed, has a date and has not been warned yet.
    /// </summary>
    public void MarkRetentionNotice(DateTimeOffset sentAt) => StampRetentionNotice(sentAt);

    /// <summary>
    /// The warning e-mail failed for good at <paramref name="failedAt"/> (the provider rejected the address): the listing is treated like one of an author who cannot
    /// be mailed, but is never deleted earlier than seven days after the rejection.
    /// </summary>
    public void MarkRetentionNoticeFailed(DateTimeOffset failedAt) => StampRetentionNotice(failedAt);

    /// <summary>
    /// Gives a legacy Closed listing that has no deletion date one (FEAT-028, US-5): six months after it was closed, but never earlier than <paramref name="legacyFloor"/> after
    /// <paramref name="now"/>, so nothing is deleted at the release and the author sees the date first. Nothing changes for a listing that has a date or is not Closed.
    /// </summary>
    /// <returns><see langword="true"/> when a date was set.</returns>
    public bool InitRetention(DateTimeOffset now, TimeSpan legacyFloor)
    {
        if (Status != ListingStatus.Closed || IsDeleted || RetentionDueAt is not null)
        {
            return false;
        }

        var original = ListingRetention.DueDateFor(ClosedAt ?? UpdatedAt);
        var floor = now + legacyFloor;
        RetentionDueAt = original > floor ? original : floor;
        return true;
    }

    private void StampRetentionNotice(DateTimeOffset at)
    {
        if (Status != ListingStatus.Closed || IsDeleted || RetentionDueAt is not { } due || RetentionNoticeAt is not null)
        {
            return;
        }

        var earliest = at + ListingRetention.WarningLead;
        RetentionNoticeAt = at;
        RetentionDueAt = due > earliest ? due : earliest;
    }

    /// <summary>The raw (untrimmed) texts must not hide control or format characters, so a leading one cannot be trimmed away first.</summary>
    private static void RequireSafeText(string? description, string? breed, string? colour)
    {
        Require(description is null || !FreeText.HasUnsafeCharacters(description, allowLineBreaks: true), "description", DomainErrorCodes.DescriptionUnsafe);
        Require(breed is null || !FreeText.HasUnsafeCharacters(breed, allowLineBreaks: false), "breed", DomainErrorCodes.BreedUnsafe);
        Require(colour is null || !FreeText.HasUnsafeCharacters(colour, allowLineBreaks: false), "colour", DomainErrorCodes.ColourUnsafe);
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
