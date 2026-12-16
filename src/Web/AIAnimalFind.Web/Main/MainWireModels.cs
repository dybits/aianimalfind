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

    /// <summary>Found listings that are not a sighting: where the animal is now (absent for Lost and for a sighting).</summary>
    public WhereNowWire? WhereNow { get; init; }

    public List<PhotoWire>? Photos { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public ViewerWire? Viewer { get; init; }

    /// <summary>FEAT-011: false when nobody can ask this listing's author for contact (imported, author erased, not Active). Absent means "unknown": the page behaves as before.</summary>
    public bool? Contactable { get; init; }

    // Author-only members: absent from the public shape.
    public ExactLocationWire? ExactLocation { get; init; }

    public string? ChipNumber { get; init; }

    public string? CloseReason { get; init; }

    public DateTimeOffset? ClosedAt { get; init; }

    public RemovalWire? Removal { get; init; }

    public string? Version { get; init; }

    // Staff only: the account email of the author. Personal data.
    public string? AuthorEmail { get; init; }

    /// <summary>FEAT-028, author only and only while Closed: the day the listing is deleted automatically and whether the warning e-mail was sent. Absent for everyone else.</summary>
    public RetentionWire? Retention { get; init; }

    // Create and edit answers only (FEAT-017): the chip number matches a live listing of the opposite type. Absent everywhere else.
    public bool? ChipMatchFound { get; init; }

    // Personal data (the exact point, the chip number): never through string formatting.
    public override string ToString() => "[redacted]";
}

public sealed record ApproximateLocationWire(double Latitude, double Longitude, int RadiusMetres);

internal sealed record ExactLocationWire(double Latitude, double Longitude, int RadiusMetres = 0)
{
    public override string ToString() => "[redacted]";
}

public sealed record PhotoWire(Guid Id, int Position);

/// <summary>Where a found animal is now: <c>WithFinder</c>, <c>Shelter</c> or <c>VetClinic</c>; the name is the public name of the shelter or clinic.</summary>
public sealed record WhereNowWire(string? Kind, string? Name);

internal sealed record ViewerWire(bool IsAuthor, bool IsStaff);

/// <summary>When a Closed listing is deleted automatically (FEAT-028): the day (UTC) and whether the warning e-mail was sent.</summary>
internal sealed record RetentionWire(DateOnly DeleteOn, bool NoticeSent);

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

    /// <summary>Found only: the finder saw the animal and it is not in custody (shown as "Sighting - not in custody").</summary>
    public bool SightingOnly { get; init; }

    /// <summary>Found listings that are not a sighting: WithFinder, Shelter or VetClinic.</summary>
    public string? WhereNowKind { get; init; }

    // FEAT-017: live chip matches newer than the last look (0 when none). AI suggestions are not counted.
    public int NewMatchCount { get; init; }

    /// <summary>FEAT-028: Closed listings with a deletion date only.</summary>
    public RetentionWire? Retention { get; init; }
}

internal sealed class MainProblemWire
{
    public string? Type { get; init; }

    /// <summary>The time a refused contact request may be tried again (<c>contact-cooldown</c>, <c>contact-daily-limit</c>); read as a raw JSON value and parsed leniently so a bad value never hides the problem code.</summary>
    public System.Text.Json.JsonElement? AvailableAgainAt { get; init; }

    public Dictionary<string, string[]?>? Errors { get; init; }

    public string? TraceId { get; init; }

    /// <summary>The open request a refused match confirmation points at (<c>match-request-received</c>); read as a raw value and parsed leniently.</summary>
    public System.Text.Json.JsonElement? RequestId { get; init; }
}

/// <summary>A page of the public search result (what Web reads of <c>GET /api/listings</c>).</summary>
internal sealed class ListingPageWire
{
    public List<ListingSummaryWire>? Items { get; init; }

    public int Page { get; init; }

    public int PageSize { get; init; }

    public int Total { get; init; }
}

/// <summary>One card of the public search result: no description, no coordinates.</summary>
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

/// <summary>The match feedback of the last 12 ISO weeks (what Web reads of <c>GET /api/moderation/match-feedback/weekly</c>): counts only.</summary>
internal sealed class MatchFeedbackWeeklyWire
{
    public List<MatchFeedbackWeekWire>? Weeks { get; init; }

    public DateTimeOffset GeneratedAt { get; init; }
}

/// <summary>One ISO week of match feedback; <see cref="WeekStart"/> is the Monday (UTC).</summary>
internal sealed class MatchFeedbackWeekWire
{
    public string? Week { get; init; }

    public DateOnly WeekStart { get; init; }

    public int Confirmed { get; init; }

    public int Rejected { get; init; }

    public bool Partial { get; init; }
}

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

// FEAT-011: the contact request wire contracts (02-architecture.md section 3). Web reads only what it shows. The enum-like values are
// strings (Main sends names), so a new name never breaks a page. None of these classes holds an e-mail address: Main never sends one.

/// <summary>
/// The public fields of a listing, as Main sends them inside contact requests (<c>ListingCard</c>): no author, no exact point, no chip,
/// no description. A listing that is not Active (or is deleted) arrives as its id and <c>available = false</c> only.
/// </summary>
public sealed class ContactCardWire
{
    public Guid Id { get; init; }

    public string? Title { get; init; }

    public string? Type { get; init; }

    public string? Species { get; init; }

    public string? AreaText { get; init; }

    public DateOnly? OccurredOn { get; init; }

    public bool SightingOnly { get; init; }

    public Guid? ThumbnailPhotoId { get; init; }

    public bool Available { get; init; }
}

/// <summary><c>GET /api/listings/{id}/contact-eligibility</c>: what the person may do about this listing, and their own Active listings to attach.</summary>
internal sealed class ContactEligibilityWire
{
    public string? State { get; init; }

    public DateTimeOffset? OpenRequestSentAt { get; init; }

    public DateTimeOffset? AvailableAgainAt { get; init; }

    public List<ContactCardWire>? EligibleListings { get; init; }

    /// <summary>The number of requests a person may send in 24 hours (<c>ContactRequests:DailyLimit</c> of Main), for the daily-limit text.</summary>
    public int? DailyLimit { get; init; }
}

/// <summary>The body of <c>POST /api/contact-requests</c>. The consent and its version are explicit facts of the request.</summary>
internal sealed record CreateContactRequestWire(Guid ListingId, IReadOnlyList<Guid> AttachedListingIds, bool Consent, int ConsentVersion);

/// <summary>The 201 answer of <c>POST /api/contact-requests</c>.</summary>
internal sealed class ContactRequestCreatedWire
{
    public Guid Id { get; init; }

    public string? Status { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }
}

/// <summary>A page of <c>GET /api/my/contact-requests</c> (the same page envelope as the other lists of Main).</summary>
internal sealed class ContactRequestPageWire
{
    public List<ContactRequestItemWire>? Items { get; init; }

    public int Page { get; init; }

    public int PageSize { get; init; }

    public int Total { get; init; }
}

/// <summary>One row of a contact request list.</summary>
internal sealed class ContactRequestItemWire
{
    public Guid Id { get; init; }

    public string? Box { get; init; }

    public string? Status { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? ExpiresAt { get; init; }

    public DateTimeOffset? ClosedAt { get; init; }

    public ContactCardWire? Target { get; init; }

    /// <summary>Received box only: how many of the requester's listings are attached.</summary>
    public int? AttachedCount { get; init; }

    public string? EmailDelivery { get; init; }

    /// <summary><c>ListingContact</c> or <c>MatchConfirmation</c> (FEAT-029); absent from an older Main, which is a listing contact.</summary>
    public string? Origin { get; init; }
}

/// <summary><c>GET</c> and <c>PUT /api/my/email-preferences</c> (FEAT-025): the AI-match e-mail choice; the chip-match e-mail is always on.</summary>
internal sealed class EmailPreferencesWire
{
    public bool AiMatchEmails { get; init; } = true;

    public bool ChipMatchEmailsAlwaysOn { get; init; } = true;
}

/// <summary><c>GET /api/my/contact-requests/summary</c>.</summary>
internal sealed class ContactSummaryWire
{
    public int ReceivedOpen { get; init; }
}

/// <summary>
/// <c>GET /api/my/contact-requests/{id}</c>. The author view carries <see cref="Attached"/> (the requester's listings); the requester view
/// has no such member, which is how Web tells the two apart.
/// </summary>
internal sealed class ContactRequestDetailWire
{
    public Guid Id { get; init; }

    public string? Status { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? ExpiresAt { get; init; }

    public DateTimeOffset? ClosedAt { get; init; }

    public ContactCardWire? Target { get; init; }

    public List<ContactCardWire>? Attached { get; init; }

    /// <summary>"received" for the author's view, "sent" for the requester's (the words of the lists). Optional.</summary>
    public string? Box { get; init; }

    public string? EmailDelivery { get; init; }

    /// <summary><c>ListingContact</c> or <c>MatchConfirmation</c> (FEAT-029); absent from an older Main, which is a listing contact.</summary>
    public string? Origin { get; init; }

    /// <summary>True when the request came from a match confirmation (the author sees the match wording).</summary>
    public bool IsMatchConfirmation => string.Equals(Origin, "MatchConfirmation", StringComparison.Ordinal);

    /// <summary>
    /// True for the author's view. An explicit <see cref="Box"/> decides (an unknown value is the requester's view, which offers no accept or
    /// decline); without it the presence of <see cref="Attached"/> does.
    /// </summary>
    public bool IsAuthorView => Box is null ? Attached is not null : string.Equals(Box, "received", StringComparison.Ordinal);
}

/// <summary>The 200 answer of accept, decline and withdraw. <c>changed = false</c> means the request had been answered already.</summary>
internal sealed class ContactAnswerWire
{
    public string? Status { get; init; }

    public bool Changed { get; init; }

    public string? EmailDelivery { get; init; }
}

/// <summary>One suggested counterpart (public fields only; the reason codes and the state are plain strings so an unknown value never fails the read).</summary>
public sealed class MatchCardWire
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

    /// <summary>What the author can do about this match (FEAT-029); null on the redirect page, in the staff view and from an older Main.</summary>
    public MatchContactWire? Contact { get; init; }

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

    /// <summary>The highest tier included in the items (FEAT-022); 0 when an older Main does not send it.</summary>
    public int ShownTier { get; init; }

    /// <summary>How many suggestions are hidden because of the tier; 0 when an older Main does not send it.</summary>
    public int HiddenCount { get; init; }

    /// <summary>The next tier that has a hidden suggestion; null when nothing is hidden.</summary>
    public int? NextTier { get; init; }

    /// <summary>
    /// The matches the author removed with "Not the same animal" and that are still live and would still be a match (FEAT-035; no <c>contact</c>). <see langword="null"/> from an older Main
    /// (the field is missing: no list is shown) - an empty list means "none" and shows no list either.
    /// </summary>
    public List<MatchCardWire>? DismissedItems { get; init; }
}

/// <summary>
/// The contact state of a match card (FEAT-029): <c>Available</c>, <c>Waiting</c>, <c>CoolDown</c>, <c>Exchanged</c> or <c>Received</c>. A plain string, so a state this client does not know
/// shows no control instead of failing the read.
/// </summary>
public sealed class MatchContactWire
{
    public string? State { get; init; }

    public DateTimeOffset? ConfirmedAt { get; init; }

    public DateTimeOffset? AvailableAgainAt { get; init; }

    public Guid? ReceivedRequestId { get; init; }
}

/// <summary>The body of <c>POST /api/listings/{id}/matches/{counterpartId}/confirmation</c>: the consent and the version of the text the person saw.</summary>
internal sealed record ConfirmMatchWire(bool Consent, int ConsentVersion);

/// <summary>The answer of a match confirmation: <c>Sent</c> (201) or <c>AlreadyConfirmed</c> (200, nothing was sent).</summary>
internal sealed class MatchConfirmationWire
{
    public string? Status { get; init; }

    public Guid? RequestId { get; init; }

    public DateTimeOffset ConfirmedAt { get; init; }

    public DateTimeOffset? ExpiresAt { get; init; }

    public bool IsRepeat => string.Equals(Status, "AlreadyConfirmed", StringComparison.Ordinal);
}
