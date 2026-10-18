using Main.Application.Results;
using Main.Domain.Listings;
using Main.Domain.Moderation;

namespace Main.Application.Moderation;

/// <summary>
/// <c>POST /api/moderation/listings/{id}/remove</c>: removes an Active or Closed listing with a reason and resolves its open reports
/// as Removed. Also allowed for a listing nobody reported (US-7/S6). Removed twice answers 409 <c>listing-not-removable</c>.
/// </summary>
public sealed class RemoveListingHandler(ModerationActionRunner runner)
{
    private static readonly ModerationActionRunner.Plan _plan = new(
        ModerationActionKind.Removed,
        ReportResolution.Removed,
        (listing, reason, now, _) =>
        {
            listing.Remove(reason, now);
            return null;
        },
        (listing, _) => listing.Status == ListingStatus.Removed,
        RequiresOpenReports: false);

    public Task<OperationResult<StaffListingView>> HandleAsync(ModerationCommand command, CancellationToken cancellationToken) =>
        runner.RunAsync(command, _plan, cancellationToken);
}

/// <summary>
/// <c>POST /api/moderation/listings/{id}/restore</c>: returns a Removed listing to the status it had before the removal (Closed when unknown, or when the author already has the maximum of Active listings) and marks its open reports Restored.
/// A listing that is not Removed answers 409 <c>listing-not-removed</c>.
/// </summary>
public sealed class RestoreListingHandler(ModerationActionRunner runner)
{
    private static readonly ModerationActionRunner.Plan _plan = new(
        ModerationActionKind.Restored,
        ReportResolution.Restored,
        (listing, _, now, limitReached) => listing.Restore(now, limitReached),
        (listing, _) => listing.Status != ListingStatus.Removed,
        RequiresOpenReports: false,
        UsesAuthorQuota: true);

    public Task<OperationResult<StaffListingView>> HandleAsync(ModerationCommand command, CancellationToken cancellationToken) =>
        runner.RunAsync(command, _plan, cancellationToken);
}

/// <summary>
/// <c>POST /api/moderation/listings/{id}/dismiss-reports</c>: resolves the open reports as Dismissed and leaves the listing as it is.
/// A listing without open reports answers 409 <c>no-open-reports</c>.
/// </summary>
public sealed class DismissReportsHandler(ModerationActionRunner runner)
{
    private static readonly ModerationActionRunner.Plan _plan = new(
        ModerationActionKind.ReportsDismissed,
        ReportResolution.Dismissed,
        Apply: (listing, _, now, _) =>
        {
            listing.Touch(now);
            return null;
        },
        (_, openReports) => openReports == 0,
        RequiresOpenReports: true);

    public Task<OperationResult<StaffListingView>> HandleAsync(ModerationCommand command, CancellationToken cancellationToken) =>
        runner.RunAsync(command, _plan, cancellationToken);
}
