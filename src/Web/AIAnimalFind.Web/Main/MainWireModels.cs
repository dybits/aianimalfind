namespace AIAnimalFind.Web.Main;

// The Main wire contracts, re-declared here on purpose: Web references no Main project (ADR-0014). Only what Web reads. The values
// are strings where Main sends enum names, so a new name never breaks a page. Classes with a location or a chip number print nothing.

internal sealed class ListingDetailsWire
{
    public Guid Id { get; init; }

    public string? Title { get; init; }

    public string? Type { get; init; }

    public string? Species { get; init; }

    public string? Status { get; init; }

    public string? AreaText { get; init; }

    public ApproximateLocationWire? ApproximateLocation { get; init; }

    public DateOnly OccurredOn { get; init; }

    public string? Description { get; init; }

    public string? Breed { get; init; }

    public string? Colour { get; init; }

    public string? Size { get; init; }

    public string? Collar { get; init; }

    public bool HasChip { get; init; }

    public bool SightingOnly { get; init; }

    public List<PhotoWire>? Photos { get; init; }

    public ContactSharedWire? ContactShared { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public ViewerWire? Viewer { get; init; }

    // Author-only members: absent from the public shape.
    public ExactLocationWire? ExactLocation { get; init; }

    public string? ChipNumber { get; init; }

    public string? CloseReason { get; init; }

    public DateTimeOffset? ClosedAt { get; init; }

    public RemovalWire? Removal { get; init; }

    public string? Version { get; init; }

    // Author only: the contact consent as saved, including the phone number the author chose to share.
    public ContactSettingsWire? ContactSettings { get; init; }

    // Staff only: the account email of the author. Personal data.
    public string? AuthorEmail { get; init; }

    // Create and edit answers only (FEAT-017): the chip number matches a live listing of the opposite type. Absent everywhere else.
    public bool? ChipMatchFound { get; init; }

    // Personal data (the exact point, the chip number): never through string formatting.
    public override string ToString() => "[redacted]";
}

internal sealed record ApproximateLocationWire(double Latitude, double Longitude, int RadiusMetres);

internal sealed record ExactLocationWire(double Latitude, double Longitude, int RadiusMetres = 0)
{
    public override string ToString() => "[redacted]";
}

internal sealed record PhotoWire(Guid Id, int Position);

public sealed record ContactSharedWire(bool Email, bool Phone);

public sealed record ContactSettingsWire(bool ShowEmail, bool ShowPhone, string? Phone)
{
    public override string ToString() => "[redacted]";
}

/// <summary>The contact details the author shares with signed-in users (members are absent when not shared). Personal data: never logged.</summary>
internal sealed record ContactWire(string? Email, string? Phone)
{
    public override string ToString() => "[redacted]";
}

internal sealed record ViewerWire(bool IsAuthor, bool IsStaff);

internal sealed record RemovalWire(string? Reason, DateTimeOffset? RemovedAt);

internal sealed class MyListingsWire
{
    public List<MyListingWire>? Items { get; init; }

    public int Page { get; init; }

    public int PageSize { get; init; }

    public int Total { get; init; }
}

internal sealed class MyListingWire
{
    public Guid Id { get; init; }

    public string? Title { get; init; }

    public string? Type { get; init; }

    public string? Species { get; init; }

    public string? Status { get; init; }

    public string? AreaText { get; init; }

    public DateOnly OccurredOn { get; init; }

    public string? CloseReason { get; init; }

    public Guid? ThumbnailPhotoId { get; init; }

    public string? RemovalReason { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    // FEAT-017: live chip matches newer than the last look (0 when none). AI suggestions are not counted.
    public int NewMatchCount { get; init; }
}

internal sealed class MainProblemWire
{
    public string? Type { get; init; }

    public Dictionary<string, string[]?>? Errors { get; init; }

    public string? TraceId { get; init; }
}

/// <summary>A page of the public search result (what Web reads of <c>GET /api/listings</c>).</summary>
internal sealed class ListingPageWire
{
    public List<ListingSummaryWire>? Items { get; init; }

    public int Page { get; init; }

    public int PageSize { get; init; }

    public int Total { get; init; }
}

/// <summary>One card of the public search result: no description, no contact, no coordinates.</summary>
public sealed class ListingSummaryWire
{
    public Guid Id { get; init; }

    public string? Title { get; init; }

    public string? Type { get; init; }

    public string? Species { get; init; }

    public string? AreaText { get; init; }

    public DateOnly OccurredOn { get; init; }

    public bool SightingOnly { get; init; }

    public Guid? ThumbnailPhotoId { get; init; }

    /// <summary>Kilometres from the search origin, one decimal, from the approximate public point (absent without an origin).</summary>
    public double? ApproxDistanceKm { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>The answer of a filed report (<c>{"reported":true}</c>).</summary>
internal sealed class ReportedWire
{
    public bool Reported { get; init; }
}

/// <summary>A page of the moderation queue (what Web reads of <c>GET /api/moderation/reports</c>).</summary>
internal sealed class ModerationQueueWire
{
    public List<ModerationQueueItemWire>? Items { get; init; }

    public int Page { get; init; }

    public int PageSize { get; init; }

    public int Total { get; init; }
}

/// <summary>One reported listing of the queue.</summary>
internal sealed class ModerationQueueItemWire
{
    public Guid ListingId { get; init; }

    public string? Title { get; init; }

    public string? Type { get; init; }

    public string? Species { get; init; }

    public string? Status { get; init; }

    public int OpenReportCount { get; init; }

    public DateTimeOffset OldestOpenReportAt { get; init; }

    public List<ReasonCountWire>? Reasons { get; init; }
}

internal sealed record ReasonCountWire(string? Reason, int Count);

/// <summary>A listing as staff see it: the staff shape, every report and the audit trail. Personal data (emails): never printed.</summary>
internal sealed class StaffListingWire
{
    public ListingDetailsWire? Listing { get; init; }

    public List<StaffReportWire>? Reports { get; init; }

    public List<AuditEntryWire>? Audit { get; init; }

    /// <summary>Set by a restore that ended Closed because the author's Active cap was full (<c>restored-as-closed-active-limit</c>).</summary>
    public string? ActionNotice { get; init; }

    public override string ToString() => "[redacted]";
}

/// <summary>A report with its reporter (staff only).</summary>
internal sealed record StaffReportWire(
    Guid Id,
    string? Reason,
    string? Comment,
    string? ReporterEmail,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ResolvedAt,
    string? Resolution)
{
    public bool IsOpen => ResolvedAt is null;

    public override string ToString() => "[redacted]";
}

/// <summary>One entry of the audit trail.</summary>
internal sealed record AuditEntryWire(
    string? Action,
    string? Reason,
    string? ActorEmail,
    DateTimeOffset OccurredAt,
    string? ResultingStatus = null,
    bool ActiveLimitApplied = false)
{
    public override string ToString() => "[redacted]";
}

/// <summary>One suggested counterpart (public fields only; the reason codes and the state are plain strings so an unknown value never fails the read).</summary>
internal sealed class MatchCardWire
{
    public Guid ListingId { get; init; }

    public string? Kind { get; init; }

    public string? Title { get; init; }

    public string? Type { get; init; }

    public string? Species { get; init; }

    public DateOnly OccurredOn { get; init; }

    public string? AreaText { get; init; }

    public Guid? ThumbnailPhotoId { get; init; }

    public int ScorePercent { get; init; }

    public string? DistanceBand { get; init; }

    public int DaysApart { get; init; }

    public List<string>? Reasons { get; init; }

    public override string ToString() => "[match card]";
}

internal sealed class ChipMatchesWire
{
    public List<MatchCardWire>? Items { get; init; }

    public int MoreCount { get; init; }
}

internal sealed class ListingMatchesWire
{
    public string? AnalysisState { get; init; }

    public string? Notice { get; init; }

    public List<MatchCardWire>? ChipItems { get; init; }

    public int MoreChipMatches { get; init; }

    public List<MatchCardWire>? Items { get; init; }
}
