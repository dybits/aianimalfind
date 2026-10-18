using Main.Application.Abstractions;
using Main.Application.Results;

namespace Main.Application.Moderation;

/// <summary>
/// <c>GET /api/moderation/listings/{id}</c>: the staff view of any listing that is not deleted, in any status (US-5/S5, US-7/S6): the
/// exact location, the author's email, the reports with their reporters and the audit trail. The endpoint has already confirmed the
/// staff role with Auth.
/// </summary>
public sealed class GetStaffListingHandler(IListingQueries listings, IModerationQueries moderation)
{
    public Task<OperationResult<StaffListingView>> HandleAsync(Guid listingId, CancellationToken cancellationToken) =>
        StaffListingLoader.LoadAsync(listings, moderation, listingId, cancellationToken);
}
