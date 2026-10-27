using System.Net;
using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Main.Application.Abstractions;

namespace Main.Infrastructure.Storage;

/// <summary>
/// The private photo container on Azure Blob Storage (ADR-0013). Access is by Microsoft Entra only (no key, no SAS); the container
/// is private. Uploads never overwrite (<c>If-None-Match: *</c>) and are always <c>image/jpeg</c>. Every failure of the storage
/// service, the credential or the connection is mapped to <see cref="PhotoStoreUnavailableException"/> without the SDK message, so
/// no storage address, request id or token detail can reach a response or a log.
/// </summary>
internal sealed class BlobPhotoStore(BlobContainerClient container) : IPhotoStore
{
    internal const string ContentType = "image/jpeg";

    private static readonly PhotoSize[] _sizes = [PhotoSize.Full, PhotoSize.Thumb];

    public async Task UploadAsync(Guid listingId, Guid photoId, PhotoSize size, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var blob = container.GetBlobClient(BlobNames.Name(listingId, photoId, size));
        var options = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = ContentType },
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
        };

        try
        {
            await blob.UploadAsync(BinaryData.FromBytes(content), options, cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.Status is (int)HttpStatusCode.Conflict or (int)HttpStatusCode.PreconditionFailed)
        {
            throw new PhotoStoreConflictException("The photo already exists in the store.");
        }
        catch (Exception exception) when (IsStorageFailure(exception, cancellationToken))
        {
            throw new PhotoStoreUnavailableException("The photo store is unavailable.", exception);
        }
    }

    public async Task<StoredPhoto?> OpenReadAsync(Guid listingId, Guid photoId, PhotoSize size, CancellationToken cancellationToken)
    {
        var blob = container.GetBlobClient(BlobNames.Name(listingId, photoId, size));

        try
        {
            var response = await blob.DownloadStreamingAsync(cancellationToken: cancellationToken);
            return new StoredPhoto(response.Value.Content, response.Value.Details.ContentLength);
        }
        catch (RequestFailedException exception) when (exception.Status == (int)HttpStatusCode.NotFound)
        {
            return null;
        }
        catch (Exception exception) when (IsStorageFailure(exception, cancellationToken))
        {
            throw new PhotoStoreUnavailableException("The photo store is unavailable.", exception);
        }
    }

    public async Task DeleteAsync(Guid listingId, Guid photoId, CancellationToken cancellationToken)
    {
        // Both renditions are attempted even when the first fails, so a half-deleted photo is as rare as possible.
        Exception? failure = null;
        foreach (var size in _sizes)
        {
            try
            {
                var blob = container.GetBlobClient(BlobNames.Name(listingId, photoId, size));
                await blob.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
            }
            catch (Exception exception) when (IsStorageFailure(exception, cancellationToken))
            {
                failure ??= exception;
            }
        }

        if (failure is not null)
        {
            throw new PhotoStoreUnavailableException("The photo store is unavailable.", failure);
        }
    }

    public async Task DeleteListingFolderAsync(Guid listingId, CancellationToken cancellationToken)
    {
        // Every blob under the prefix goes, whatever its name: this also removes orphans of earlier failed cleanups. A folder that is
        // empty or missing lists nothing, which is success (idempotent). All blobs are attempted; the first failure is reported at the end.
        Exception? failure = null;
        try
        {
            await foreach (var item in container.GetBlobsAsync(BlobTraits.None, BlobStates.None, BlobNames.ListingFolder(listingId), cancellationToken))
            {
                try
                {
                    await container.GetBlobClient(item.Name).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
                }
                catch (Exception exception) when (IsStorageFailure(exception, cancellationToken))
                {
                    failure ??= exception;
                }
            }
        }
        catch (Exception exception) when (IsStorageFailure(exception, cancellationToken))
        {
            failure ??= exception;
        }

        if (failure is not null)
        {
            throw new PhotoStoreUnavailableException("The photo store is unavailable.", failure);
        }
    }

    /// <summary>
    /// True for everything the storage call can fail with that is not the caller going away: a service error, a failed or missing
    /// credential, a connection problem, a timeout. A cancellation requested by the caller is not a storage failure.
    /// </summary>
    internal static bool IsStorageFailure(Exception exception, CancellationToken callerToken) => exception switch
    {
        OperationCanceledException => !callerToken.IsCancellationRequested,
        RequestFailedException or AuthenticationFailedException or HttpRequestException or IOException or TimeoutException => true,
        AggregateException aggregate => aggregate.InnerExceptions.All(inner => IsStorageFailure(inner, callerToken)),
        _ => false,
    };
}
