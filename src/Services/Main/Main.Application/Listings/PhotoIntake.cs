using System.Diagnostics;
using Main.Application.Abstractions;
using Main.Application.Listings.Create;
using Main.Application.Observability;
using Main.Application.Photos;
using Microsoft.Extensions.Logging;

namespace Main.Application.Listings;

/// <summary>
/// The photo steps shared by creating and editing a listing, in the order that protects the service: every file is looked at (header
/// only) before any is decoded, files are decoded one after the other, the renditions are uploaded outside the database transaction
/// (the transaction may be repeated by the retry strategy, an upload must not), and whatever goes wrong after an upload deletes the
/// uploaded blobs again. A handler creates it with its own logger, so the log events keep the handler's category.
/// </summary>
internal sealed class PhotoIntake(IImageProcessor images, IPhotoStore store, MainMetrics metrics, ILogger logger)
{
    /// <summary>Looks at every file (size, type, header limits) before any of them is decoded; all problems are reported together.</summary>
    public async Task<Dictionary<string, string[]>> CheckAsync(IReadOnlyList<PhotoUpload> photos, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        for (var index = 0; index < photos.Count; index++)
        {
            var upload = photos[index];
            RejectedImage? rejected;
            await using (var stream = upload.Open())
            {
                rejected = await images.CheckAsync(stream, cancellationToken);
            }

            if (rejected is not null)
            {
                errors[$"photos[{index}]"] = [rejected.Code];
                metrics.PhotoRejected(rejected.Code);
                MainLog.PhotoRejected(logger, rejected.Code, upload.Length);
            }
        }

        return errors;
    }

    /// <summary>Processes the files one after the other: a request never holds more than one decoded image.</summary>
    /// <exception cref="ImageProcessingBusyException">No decode slot became free in time.</exception>
    public async Task<(List<ProcessedImage> Images, Dictionary<string, string[]> Errors)> ProcessAsync(
        IReadOnlyList<PhotoUpload> photos,
        CancellationToken cancellationToken)
    {
        var accepted = new List<ProcessedImage>(photos.Count);
        var errors = new Dictionary<string, string[]>();

        for (var index = 0; index < photos.Count; index++)
        {
            var upload = photos[index];
            var started = Stopwatch.GetTimestamp();

            ImageProcessingResult result;
            await using (var stream = upload.Open())
            {
                result = await images.ProcessAsync(stream, cancellationToken);
            }

            metrics.PhotoProcessed(Stopwatch.GetElapsedTime(started));

            switch (result)
            {
                case ProcessedImage image:
                    accepted.Add(image);
                    break;

                case RejectedImage rejected:
                    errors[$"photos[{index}]"] = [rejected.Code];
                    metrics.PhotoRejected(rejected.Code);
                    MainLog.PhotoRejected(logger, rejected.Code, upload.Length);
                    break;

                default:
                    throw new InvalidOperationException("The image processor returned an unknown result.");
            }
        }

        return (accepted, errors);
    }

    /// <summary>Uploads both renditions of every photo. On a store failure the blobs written so far are deleted and the failure is reported as <see langword="false"/>.</summary>
    public async Task<bool> UploadAsync(Guid listingId, IReadOnlyList<Guid> photoIds, IReadOnlyList<ProcessedImage> processed, CancellationToken cancellationToken)
    {
        var started = new List<Guid>(photoIds.Count);
        try
        {
            for (var index = 0; index < processed.Count; index++)
            {
                // Recorded before the upload: a photo whose second rendition fails still has a first one to delete.
                started.Add(photoIds[index]);
                await store.UploadAsync(listingId, photoIds[index], PhotoSize.Full, processed[index].Full, cancellationToken);
                await store.UploadAsync(listingId, photoIds[index], PhotoSize.Thumb, processed[index].Thumb, cancellationToken);
            }

            return true;
        }
        catch (Exception exception) when (exception is PhotoStoreUnavailableException or PhotoStoreConflictException)
        {
            await CleanUpAsync(listingId, started);
            return false;
        }
        catch (Exception)
        {
            // Cancellation or a bug: the request is over, but the blobs written so far must not stay behind.
            await CleanUpAsync(listingId, started);
            throw;
        }
    }

    /// <summary>
    /// Deletes the blobs of photos that are not (or no longer) referenced by a row. Best effort and independent of the request's
    /// cancellation: a failure is logged (ids and the exception type only) and never changes the answer. A blob that stays behind is
    /// never served, because no row points to it.
    /// </summary>
    public async Task CleanUpAsync(Guid listingId, IReadOnlyList<Guid> photoIds)
    {
        foreach (var photoId in photoIds)
        {
            try
            {
                await store.DeleteAsync(listingId, photoId, CancellationToken.None);
            }
            catch (Exception exception) when (exception is PhotoStoreUnavailableException)
            {
                MainLog.BlobCleanupFailed(logger, listingId, photoId, exception.GetType().Name);
            }
        }
    }
}
