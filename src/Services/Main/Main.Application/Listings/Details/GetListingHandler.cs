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
    /// <param name="id">The listing id from the route.</param>
    /// <param name="viewerId">The token <c>sub</c> of a signed-in viewer, or <see langword="null"/> for a visitor.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task<OperationResult<ListingDetailsView>> HandleAsync(Guid id, Guid? viewerId, CancellationToken cancellationToken)
    {
        var row = await queries.GetPublicAsync(id, cancellationToken);
        if (row is null)
        {
            return OperationResult<ListingDetailsView>.NotFound();
        }

        var viewer = ListingVisibility.ViewerOf(viewerId, row.AuthorId);
        switch (ListingVisibility.DecideListing(viewer, row.Status, row.IsDeleted))
        {
            case ListingVisibilityDecision.ShowPublic:
                return OperationResult<ListingDetailsView>.Ok(ListingViews.ForPublic(row));

            case ListingVisibilityDecision.ShowAuthor:
                var authorOnly = await queries.GetAuthorOnlyAsync(id, row.AuthorId, cancellationToken);
                return authorOnly is null
                    ? OperationResult<ListingDetailsView>.NotFound()
                    : OperationResult<ListingDetailsView>.Ok(ListingViews.ForAuthor(row, authorOnly));

            case ListingVisibilityDecision.Gone:
                return OperationResult<ListingDetailsView>.Gone();

            default:
                return OperationResult<ListingDetailsView>.NotFound();
        }
    }
}
