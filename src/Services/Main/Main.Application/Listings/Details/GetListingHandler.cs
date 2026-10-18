using Main.Application.Abstractions;
using Main.Application.Results;

namespace Main.Application.Listings.Details;

/// <summary>
/// <c>GET /api/listings/{id}</c>: the detail of a listing for the viewer (US-5). Visibility is decided by the pure
/// <see cref="ListingVisibility"/> policy; an unknown, deleted or Removed listing answers one and the same not-found, a Closed
/// listing answers "gone" without any detail to everyone but its author.
/// </summary>
public sealed class GetListingHandler(IListingQueries queries)
{
    /// <summary>The detail for a viewer whose staff role is not known (a visitor, a user, the author).</summary>
    public Task<OperationResult<ListingDetailsView>> HandleAsync(Guid id, Guid? viewerId, CancellationToken cancellationToken) =>
        HandleAsync(id, viewerId, isStaff: false, cancellationToken);

    /// <summary>The detail for a viewer; <paramref name="isStaff"/> is true when Auth confirmed a Moderator or Admin role for this request (ignored for a visitor).</summary>
    public async Task<OperationResult<ListingDetailsView>> HandleAsync(Guid id, Guid? viewerId, bool isStaff, CancellationToken cancellationToken)
    {
        var row = await queries.GetPublicAsync(id, cancellationToken);
        if (row is null)
        {
            return OperationResult<ListingDetailsView>.NotFound();
        }

        var viewer = ListingVisibility.ViewerOf(viewerId, row.AuthorId, isStaff);
        switch (ListingVisibility.DecideListing(viewer, row.Status, row.IsDeleted))
        {
            case ListingVisibilityDecision.ShowPublic:
                return OperationResult<ListingDetailsView>.Ok(ListingViews.ForPublic(row));

            case ListingVisibilityDecision.ShowAuthor:
                var authorOnly = await queries.GetAuthorOnlyAsync(id, row.AuthorId, cancellationToken);
                return authorOnly is null
                    ? OperationResult<ListingDetailsView>.NotFound()
                    : OperationResult<ListingDetailsView>.Ok(ListingViews.ForAuthor(row, authorOnly));

            case ListingVisibilityDecision.ShowStaff:
                var staffOnly = await queries.GetAuthorOnlyAsync(id, row.AuthorId, cancellationToken);
                if (staffOnly is null)
                {
                    return OperationResult<ListingDetailsView>.NotFound();
                }

                var email = await queries.GetAuthorEmailAsync(row.AuthorId, cancellationToken);
                return OperationResult<ListingDetailsView>.Ok(ListingViews.ForStaff(row, staffOnly, email));

            case ListingVisibilityDecision.Gone:
                return OperationResult<ListingDetailsView>.Gone();

            default:
                return OperationResult<ListingDetailsView>.NotFound();
        }
    }
}
