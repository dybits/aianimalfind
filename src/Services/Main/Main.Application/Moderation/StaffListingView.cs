using Main.Application.Abstractions;
using Main.Application.Listings.Details;
using Main.Application.Results;

namespace Main.Application.Moderation;

/// <summary>A listing as staff see it: the staff shape of the detail, the newest reports (with the reporter's email) and audit entries, with the totals.</summary>
public sealed record StaffListingView(
    ListingDetailsView Listing,
    IReadOnlyList<StaffReportRow> Reports,
    IReadOnlyList<AuditRow> Audit,
    int TotalReports = -1,
    int TotalAudit = -1)
{
    /// <summary>The notice code of a restore that ended Closed because the author's Active cap was full.</summary>
    public const string RestoredAsClosedActiveLimit = "restored-as-closed-active-limit";

    /// <summary>A one-off hint for the caller of an action (response only, never stored); <see langword="null"/> when there is none.</summary>
    public string? ActionNotice { get; init; }

    /// <summary>The number of reports in all (the list carries the newest <see cref="StaffListLimits.Max"/>).</summary>
    public int ReportsInAll => TotalReports < 0 ? Reports.Count : TotalReports;

    /// <summary>The number of audit entries in all.</summary>
    public int AuditInAll => TotalAudit < 0 ? Audit.Count : TotalAudit;
}

/// <summary>Builds a <see cref="StaffListingView"/> from the read ports (shared by the staff detail and the three actions).</summary>
internal static class StaffListingLoader
{
    /// <summary>The staff view of a listing, or not-found for an unknown or soft-deleted one.</summary>
    public static async Task<OperationResult<StaffListingView>> LoadAsync(
        IListingQueries listings,
        IModerationQueries moderation,
        Guid listingId,
        CancellationToken cancellationToken)
    {
        var row = await listings.GetPublicAsync(listingId, cancellationToken);
        if (row is null || row.IsDeleted)
        {
            return OperationResult<StaffListingView>.NotFound();
        }

        var details = await listings.GetAuthorOnlyAsync(listingId, row.AuthorId, cancellationToken);
        if (details is null)
        {
            return OperationResult<StaffListingView>.NotFound();
        }

        var email = await listings.GetAuthorEmailAsync(row.AuthorId, cancellationToken);
        var reports = await moderation.GetReportsAsync(listingId, cancellationToken);
        var audit = await moderation.GetAuditAsync(listingId, cancellationToken);

        var totalReports = reports.Count;
        var totalAudit = audit.Count;
        if (reports.Count >= StaffListLimits.Max || audit.Count >= StaffListLimits.Max)
        {
            var totals = await moderation.GetTotalsAsync(listingId, cancellationToken);
            totalReports = Math.Max(totals.Reports, reports.Count);
            totalAudit = Math.Max(totals.Audit, audit.Count);
        }

        return OperationResult<StaffListingView>.Ok(new StaffListingView(ListingViews.ForStaff(row, details, email), reports, audit, totalReports, totalAudit));
    }
}
