using Main.Domain.Listings;
using Main.Domain.Moderation;

namespace Main.Application.Abstractions;

/// <summary>The read side of moderation (US-7): the queue and the reports and audit trail of one listing. <c>AsNoTracking</c> projections.</summary>
public interface IModerationQueries
{
    /// <summary>
    /// One page of the listings with unresolved reports (deleted listings excluded), most reports first, oldest unresolved report first,
    /// each with its reasons.
    /// </summary>
    Task<ModerationQueuePage> GetQueueAsync(int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Every report of the listing, newest first, with the reporter's email (staff only).</summary>
    Task<IReadOnlyList<StaffReportRow>> GetReportsAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary>The audit trail of the listing, newest first.</summary>
    Task<IReadOnlyList<AuditRow>> GetAuditAsync(Guid listingId, CancellationToken cancellationToken);
}

/// <summary>How many open reports gave one reason.</summary>
public sealed record ReasonCount(ReportReason Reason, int Count);

/// <summary>One reported listing of the queue.</summary>
public sealed record ModerationQueueRow(
    Guid ListingId,
    string Title,
    ListingType Type,
    Species Species,
    ListingStatus Status,
    int OpenReportCount,
    DateTimeOffset OldestOpenReportAt,
    IReadOnlyList<ReasonCount> Reasons);

/// <summary>A page of the queue and the number of reported listings.</summary>
public sealed record ModerationQueuePage(IReadOnlyList<ModerationQueueRow> Items, int Total);

/// <summary>A report as staff see it. The reporter's email is personal data: never logged.</summary>
public sealed record StaffReportRow(
    Guid Id,
    ReportReason Reason,
    string? Comment,
    string? ReporterEmail,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ResolvedAt,
    ReportResolution? Resolution)
{
    public override string ToString() => "[redacted]";
}

/// <summary>An audit entry as staff see it. The actor's email is personal data: never logged.</summary>
public sealed record AuditRow(ModerationActionKind Action, string Reason, string ActorEmail, DateTimeOffset OccurredAt)
{
    public override string ToString() => "[redacted]";
}
