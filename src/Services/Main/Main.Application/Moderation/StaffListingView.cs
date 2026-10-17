using Main.Application.Abstractions;
using Main.Application.Listings.Details;
using Main.Application.Results;

namespace Main.Application.Moderation;

/// <summary>A listing as staff see it: the staff shape of the detail, every report (with the reporter's email) and the audit trail.</summary>
public sealed record StaffListingView(ListingDetailsView Listing, IReadOnlyList<StaffReportRow> Reports, IReadOnlyList<AuditRow> Audit);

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

        return OperationResult<StaffListingView>.Ok(new StaffListingView(ListingViews.ForStaff(row, details, email), reports, audit));
    }
}
