using Main.Api.Features.Listings;
using Main.Application.Moderation;
using Main.Domain.Listings;
using Main.Domain.Moderation;

namespace Main.Api.Features.Moderation;

/// <summary>A page of the moderation queue: listings with unresolved reports.</summary>
/// <param name="Items">The listings of this page: most unresolved reports first, then the oldest unresolved report.</param>
/// <param name="Page">The 1-based page number.</param>
/// <param name="PageSize">The page size.</param>
/// <param name="Total">The number of reported listings.</param>
internal sealed record ModerationQueueResponse(IReadOnlyList<ModerationQueueItemResponse> Items, int Page, int PageSize, int Total)
{
    public static ModerationQueueResponse From(ModerationQueueView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        return new ModerationQueueResponse(
            [.. view.Items.Select(item => new ModerationQueueItemResponse(
                item.ListingId,
                item.Title,
                item.Type,
                item.Species,
                item.Status,
                item.OpenReportCount,
                item.OldestOpenReportAt,
                [.. item.Reasons.Select(reason => new ReasonCountResponse(reason.Reason, reason.Count))]))],
            view.Page,
            view.PageSize,
            view.Total);
    }
}

/// <summary>One reported listing in the queue.</summary>
/// <param name="ListingId">The listing id.</param>
/// <param name="Title">The generated title.</param>
/// <param name="Type">Lost or Found.</param>
/// <param name="Species">The species.</param>
/// <param name="Status">Active or Closed (a Removed listing has no open report).</param>
/// <param name="OpenReportCount">How many unresolved reports the listing has.</param>
/// <param name="OldestOpenReportAt">When the oldest unresolved report was filed (UTC).</param>
/// <param name="Reasons">The reasons of the unresolved reports with their counts.</param>
internal sealed record ModerationQueueItemResponse(
    Guid ListingId,
    string Title,
    ListingType Type,
    Species Species,
    ListingStatus Status,
    int OpenReportCount,
    DateTimeOffset OldestOpenReportAt,
    IReadOnlyList<ReasonCountResponse> Reasons);

/// <summary>How many unresolved reports gave one reason.</summary>
/// <param name="Reason">OffensiveContent, SpamOrScam, WrongOrFake or Other.</param>
/// <param name="Count">The number of reports.</param>
internal sealed record ReasonCountResponse(ReportReason Reason, int Count);

/// <summary>A listing as staff see it: the staff shape of the detail, every report and the audit trail. Personal data (emails): staff only.</summary>
/// <param name="Listing">The staff shape of the listing (exact location, chip number, removal, the author's email).</param>
/// <param name="Reports">The newest 50 reports of the listing, newest first, with the reporter's email.</param>
/// <param name="Audit">The newest 50 audit entries of the listing, newest first.</param>
/// <param name="TotalReports">The number of reports in all.</param>
/// <param name="TotalAudit">The number of audit entries in all.</param>
/// <param name="ActionNotice">Set by a restore that ended Closed because the author already had 20 Active listings (<c>restored-as-closed-active-limit</c>); not stored, absent otherwise.</param>
internal sealed record StaffListingResponse(
    ListingDetailsResponse Listing,
    IReadOnlyList<StaffReportResponse> Reports,
    IReadOnlyList<AuditEntryResponse> Audit,
    int TotalReports,
    int TotalAudit,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ActionNotice = null)
{
    public static StaffListingResponse From(StaffListingView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        return new StaffListingResponse(
            ListingResponseMapper.ToResponse(view.Listing),
            [.. view.Reports.Select(report => new StaffReportResponse(
                report.Id, report.Reason, report.Comment, report.ReporterEmail, report.CreatedAt, report.ResolvedAt, report.Resolution))],
            [.. view.Audit.Select(entry => new AuditEntryResponse(entry.Action, entry.Reason, entry.ActorEmail, entry.OccurredAt, entry.ResultingStatus, entry.ActiveLimitApplied))],
            view.ReportsInAll,
            view.AuditInAll,
            view.ActionNotice);
    }
}

/// <summary>A report as staff see it.</summary>
/// <param name="Id">The report id.</param>
/// <param name="Reason">Why the listing was reported.</param>
/// <param name="Comment">The reporter's comment, when given.</param>
/// <param name="ReporterEmail">The reporter's account email (staff only, never shown to the author).</param>
/// <param name="CreatedAt">When the report was filed (UTC).</param>
/// <param name="ResolvedAt">When a moderator resolved it (UTC); absent while it is open.</param>
/// <param name="Resolution">How it was resolved: Removed, Restored or Dismissed; absent while it is open.</param>
internal sealed record StaffReportResponse(
    Guid Id,
    ReportReason Reason,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Comment,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ReporterEmail,
    DateTimeOffset CreatedAt,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ResolvedAt,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ReportResolution? Resolution)
{
    public override string ToString() => "[redacted]";
}

/// <summary>One entry of the audit trail.</summary>
/// <param name="Action">Removed, Restored or ReportsDismissed.</param>
/// <param name="Reason">The reason the moderator gave.</param>
/// <param name="ActorEmail">The moderator's account email at that time; absent after the moderator deleted the account.</param>
/// <param name="OccurredAt">When it happened (UTC).</param>
/// <param name="ResultingStatus">The status the listing had after the action (Removed, Active or Closed); absent for a dismissal and for entries written before this was recorded.</param>
/// <param name="ActiveLimitApplied">True when a restore ended Closed instead of Active because the author already had 20 Active listings.</param>
internal sealed record AuditEntryResponse(
    ModerationActionKind Action,
    string Reason,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ActorEmail,
    DateTimeOffset OccurredAt,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ListingStatus? ResultingStatus = null,
    bool ActiveLimitApplied = false)
{
    public override string ToString() => "[redacted]";
}

/// <summary>The body of the three moderator actions.</summary>
/// <param name="Reason">1 to 500 characters; shown to the author for a removal and kept in the audit trail.</param>
internal sealed record ModerationReasonRequest(string? Reason);

/// <summary>The match feedback of the last 12 ISO weeks (FEAT-034): counts only, no identifier, name or location.</summary>
/// <param name="Weeks">Exactly 12 weeks, newest first, zero-filled.</param>
/// <param name="GeneratedAt">The time the counts were read.</param>
internal sealed record MatchFeedbackWeeklyResponse(IReadOnlyList<MatchFeedbackWeekResponse> Weeks, DateTimeOffset GeneratedAt)
{
    public static MatchFeedbackWeeklyResponse From(Main.Application.Moderation.MatchFeedback.MatchFeedbackWeeklyView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        return new MatchFeedbackWeeklyResponse(
            [.. view.Weeks.Select(week => new MatchFeedbackWeekResponse(
                week.Week,
                week.WeekStart.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                week.Confirmed,
                week.Rejected,
                week.IsPartial))],
            view.GeneratedAt);
    }
}

/// <summary>One ISO week of match feedback.</summary>
/// <param name="Week">The ISO 8601 week label (ISO year), for example <c>2026-W50</c>.</param>
/// <param name="WeekStart">The Monday of the week, UTC, <c>yyyy-MM-dd</c>.</param>
/// <param name="Confirmed">Matches confirmed ("this is my pet") in the week, one per side.</param>
/// <param name="Rejected">Matches rejected ("not my pet") in the week that still stand.</param>
/// <param name="Partial">True only for the current week, which is not over yet.</param>
internal sealed record MatchFeedbackWeekResponse(string Week, string WeekStart, int Confirmed, int Rejected, bool Partial);
