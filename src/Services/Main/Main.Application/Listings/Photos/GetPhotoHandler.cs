using Main.Application.Abstractions;
using Main.Application.Results;

namespace Main.Application.Listings.Photos;

/// <summary>A photo ready to be streamed. Dispose it when the response has been written.</summary>
/// <param name="Download">The open stored photo.</param>
/// <param name="PublicCacheable"><see langword="true"/> for a photo of an Active listing (a private cache may keep it for a few minutes).</param>
public sealed record PhotoContent(StoredPhoto Download, bool PublicCacheable) : IAsyncDisposable
{
    public ValueTask DisposeAsync() => Download.DisposeAsync();
}

/// <summary>
/// <c>GET /api/listings/{id}/photos/{photoId}</c>: serves a stored photo after the same visibility check as the detail (BR-7, US-5/S4).
/// The photo of an Active listing is public; the photos of a Closed or Removed listing go to its author only; deleted and unknown
/// photos are one and the same not-found. The blobs are private: nothing else can reach them.
/// </summary>
public sealed class GetPhotoHandler(IListingQueries queries, IPhotoStore store)
{
    /// <summary>The photo for a viewer whose staff role is not known (a visitor, a user, the author).</summary>
    public Task<OperationResult<PhotoContent>> HandleAsync(Guid listingId, Guid photoId, PhotoSize size, Guid? viewerId, CancellationToken cancellationToken) =>
        HandleAsync(listingId, photoId, size, viewerId, isStaff: false, cancellationToken);

    /// <summary>The photo for a viewer; <paramref name="isStaff"/> (Auth confirmed a Moderator or Admin role for this request) lets staff read the photos of Closed and Removed listings, never cached.</summary>
    public Task<OperationResult<PhotoContent>> HandleAsync(
        Guid listingId,
        Guid photoId,
        PhotoSize size,
        Guid? viewerId,
        bool isStaff,
        CancellationToken cancellationToken) =>
        HandleAsync(listingId, photoId, size, viewerId, _ => Task.FromResult(isStaff), cancellationToken);

    /// <summary>
    /// The photo for a viewer whose staff role is asked <b>lazily</b>: <paramref name="isStaffAsync"/> (it may call Auth) runs only when the
    /// listing is Closed or Removed, not deleted, and the viewer is a signed-in user other than its author. The photos of an Active listing never wait for it.
    /// </summary>
    public async Task<OperationResult<PhotoContent>> HandleAsync(
        Guid listingId,
        Guid photoId,
        PhotoSize size,
        Guid? viewerId,
        Func<CancellationToken, Task<bool>> isStaffAsync,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(isStaffAsync);

        var access = await queries.GetPhotoAccessAsync(listingId, photoId, cancellationToken);
        if (access is null)
        {
            return OperationResult<PhotoContent>.NotFound();
        }

        var viewer = ListingVisibility.ViewerOf(viewerId, access.AuthorId);
        var decision = ListingVisibility.DecidePhoto(viewer, access.Status, access.IsDeleted);
        if (decision == PhotoVisibilityDecision.NotFound
            && !access.IsDeleted
            && viewer == ViewerKind.User
            && await isStaffAsync(cancellationToken))
        {
            decision = ListingVisibility.DecidePhoto(ViewerKind.Staff, access.Status, access.IsDeleted);
        }

        if (decision == PhotoVisibilityDecision.NotFound)
        {
            return OperationResult<PhotoContent>.NotFound();
        }

        StoredPhoto? download;
        try
        {
            download = await store.OpenReadAsync(listingId, photoId, size, cancellationToken);
        }
        catch (PhotoStoreUnavailableException)
        {
            return OperationResult<PhotoContent>.Unavailable(ResultCodes.PhotoStoreUnavailable);
        }

        return download is null
            ? OperationResult<PhotoContent>.NotFound()
            : OperationResult<PhotoContent>.Ok(new PhotoContent(download, decision == PhotoVisibilityDecision.PublicCacheable));
    }
}
