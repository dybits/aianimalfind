using System.Diagnostics;
using FluentValidation;
using Main.Application.Abstractions;
using Main.Application.Listings.Details;
using Main.Application.Observability;
using Main.Application.Photos;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.Listings.Create;

/// <summary>
/// <c>POST /api/listings</c> (US-1, design section 6.1). The order is deliberate: validate the input, check the caps cheaply (so a
/// user over the cap costs no image decoding), process the photos one by one, upload them, and only then write the rows in one
/// transaction that first takes the user's lock and counts the caps again (two parallel requests cannot both pass). Photos are
/// uploaded outside the transaction, because the database transaction may be repeated by the retry strategy and an upload must not;
/// whatever goes wrong after an upload deletes the uploaded blobs again.
/// </summary>
public sealed class CreateListingHandler(
    IValidator<CreateListingCommand> validator,
    IQuotaCounter quota,
    IImageProcessor images,
    IPhotoStore store,
    IUnitOfWork unitOfWork,
    IListingRepository listings,
    IAuthorDirectory authors,
    IOutbox outbox,
    ISequentialIdGenerator ids,
    TimeProvider time,
    IOptions<ListingsOptions> options,
    MainMetrics metrics,
    ILogger<CreateListingHandler> logger)
{
    private static readonly TimeSpan _dailyWindow = TimeSpan.FromHours(24);

    public async Task<OperationResult<ListingDetailsView>> HandleAsync(CreateListingCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var validation = await validator.ValidateAsync(command, cancellationToken);
        if (!validation.IsValid)
        {
            return OperationResult<ListingDetailsView>.Invalid(ValidationErrors.From(validation));
        }

        var limits = options.Value;

        // A cheap look at the caps before any photo is decoded. The authoritative check is the one under the lock below.
        var denied = await CheckCapsAsync(command.UserId, limits, cancellationToken);
        if (denied is not null)
        {
            return denied;
        }

        // All files are looked at (header only) before any is decoded: a bad last file costs no decoding of the earlier ones.
        var checkErrors = await CheckPhotosAsync(command, cancellationToken);
        if (checkErrors.Count > 0)
        {
            return OperationResult<ListingDetailsView>.Invalid(checkErrors);
        }

        (List<ProcessedImage> Images, Dictionary<string, string[]> Errors) processed;
        try
        {
            processed = await ProcessPhotosAsync(command, cancellationToken);
        }
        catch (ImageProcessingBusyException)
        {
            // Nothing was uploaded or saved yet: only a wait is asked of the person.
            return OperationResult<ListingDetailsView>.Unavailable(ResultCodes.ImageProcessingBusy);
        }

        if (processed.Errors.Count > 0)
        {
            return OperationResult<ListingDetailsView>.Invalid(processed.Errors);
        }

        var listingId = ids.NewId();
        var photoIds = processed.Images.Select(_ => ids.NewId()).ToList();

        var uploadFailure = await UploadAsync(listingId, photoIds, processed.Images, cancellationToken);
        if (uploadFailure is not null)
        {
            return uploadFailure;
        }

        return await SaveAsync(command, listingId, photoIds, processed.Images, limits, cancellationToken);
    }

    /// <summary>Looks at every file (size, type, header limits) before any of them is decoded; all problems are reported together.</summary>
    private async Task<Dictionary<string, string[]>> CheckPhotosAsync(CreateListingCommand command, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        for (var index = 0; index < command.Photos.Count; index++)
        {
            var upload = command.Photos[index];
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
    private async Task<(List<ProcessedImage> Images, Dictionary<string, string[]> Errors)> ProcessPhotosAsync(
        CreateListingCommand command,
        CancellationToken cancellationToken)
    {
        var accepted = new List<ProcessedImage>(command.Photos.Count);
        var errors = new Dictionary<string, string[]>();

        for (var index = 0; index < command.Photos.Count; index++)
        {
            var upload = command.Photos[index];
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

    private async Task<OperationResult<ListingDetailsView>?> UploadAsync(
        Guid listingId,
        List<Guid> photoIds,
        List<ProcessedImage> processed,
        CancellationToken cancellationToken)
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

            return null;
        }
        catch (Exception exception) when (exception is PhotoStoreUnavailableException or PhotoStoreConflictException)
        {
            await CleanUpAsync(listingId, started);
            return OperationResult<ListingDetailsView>.Unavailable(ResultCodes.PhotoStoreUnavailable);
        }
        catch (Exception)
        {
            // Cancellation or a bug: the request is over, but the blobs written so far must not stay behind.
            await CleanUpAsync(listingId, started);
            throw;
        }
    }

    private async Task<OperationResult<ListingDetailsView>> SaveAsync(
        CreateListingCommand command,
        Guid listingId,
        List<Guid> photoIds,
        List<ProcessedImage> processed,
        ListingsOptions limits,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        Listing? created = null;
        Listing? lastBuilt = null;
        OperationResult<ListingDetailsView>? denied = null;

        try
        {
            await unitOfWork.RunAsync(
                async token =>
                {
                    // The operation may run again after a transient fault: start from nothing every time.
                    created = null;
                    denied = null;

                    if (!await unitOfWork.AcquireUserQuotaLockAsync(command.UserId, token))
                    {
                        denied = OperationResult<ListingDetailsView>.Conflict(ResultCodes.TryAgain);
                        return false;
                    }

                    denied = EvaluateCaps(await quota.GetAsync(command.UserId, now - _dailyWindow, token), limits, now);
                    if (denied is not null)
                    {
                        return false;
                    }

                    await authors.UpsertAsync(command.UserId, command.Email, now, token);

                    var listing = Listing.Create(ToNewListing(command, listingId, photoIds, processed), now, limits.MaxPhotos);
                    lastBuilt = listing;
                    listings.Add(listing);
                    foreach (var photo in listing.Photos)
                    {
                        outbox.AddPhotoUploaded(listing, photo, now);
                    }

                    await unitOfWork.SaveChangesAsync(token);
                    created = listing;
                    return true;
                },
                cancellationToken);
        }
        catch (DomainException exception)
        {
            await CleanUpAsync(listingId, photoIds);
            return OperationResult<ListingDetailsView>.Invalid(exception.Field, exception.Code);
        }
        catch (OperationCanceledException)
        {
            await CleanUpAsync(listingId, photoIds);
            throw;
        }
        catch (Exception exception)
        {
            MainLog.CreateFailed(logger, command.UserId, exception.GetType().Name);

            // An unclear commit (the connection dropped while the commit was answered) may have saved the listing: then its photos
            // must stay, and the person gets the created listing. If the check itself fails the blobs are left (never served).
            var saved = await WasSavedAsync(command.UserId, listingId);
            if (saved is true && lastBuilt is not null)
            {
                metrics.ListingCreated(lastBuilt.Type.ToString());
                MainLog.ListingCreated(logger, lastBuilt.Id, command.UserId, lastBuilt.Photos.Count);
                return OperationResult<ListingDetailsView>.Created(ListingViews.ForAuthor(lastBuilt));
            }

            if (saved is false)
            {
                await CleanUpAsync(listingId, photoIds);
            }

            return OperationResult<ListingDetailsView>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        if (created is null)
        {
            await CleanUpAsync(listingId, photoIds);
            return denied ?? OperationResult<ListingDetailsView>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        metrics.ListingCreated(created.Type.ToString());
        MainLog.ListingCreated(logger, created.Id, command.UserId, created.Photos.Count);
        return OperationResult<ListingDetailsView>.Created(ListingViews.ForAuthor(created));
    }

    private async Task<OperationResult<ListingDetailsView>?> CheckCapsAsync(Guid userId, ListingsOptions limits, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        try
        {
            return EvaluateCaps(await quota.GetAsync(userId, now - _dailyWindow, cancellationToken), limits, now);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.CreateFailed(logger, userId, exception.GetType().Name);
            return OperationResult<ListingDetailsView>.Unavailable(ResultCodes.DatabaseUnavailable);
        }
    }

    /// <summary>
    /// The daily cap first (it has a time to wait: the oldest listing of the window plus 24 hours), then the active cap. A cap that is
    /// reached stops the request; nothing is saved.
    /// </summary>
    internal static OperationResult<ListingDetailsView>? EvaluateCaps(ListingQuota counts, ListingsOptions limits, DateTimeOffset now)
    {
        if (counts.CreatedInWindow >= limits.DailyCreateLimit)
        {
            var oldest = counts.OldestCreatedInWindow ?? now;
            var wait = oldest + _dailyWindow - now;
            return OperationResult<ListingDetailsView>.TooManyRequests(ResultCodes.DailyListingLimit, wait > TimeSpan.Zero ? wait : TimeSpan.FromSeconds(1));
        }

        return counts.ActiveCount >= limits.ActiveLimit
            ? OperationResult<ListingDetailsView>.Conflict(ResultCodes.ActiveListingLimit)
            : null;
    }

    private static NewListing ToNewListing(CreateListingCommand command, Guid listingId, List<Guid> photoIds, List<ProcessedImage> processed) => new(
        listingId,
        command.UserId,
        command.Type,
        command.Species,
        command.OccurredOn,
        command.AreaText,
        GeoPoint.Create(command.Latitude, command.Longitude),
        command.RadiusMetres,
        command.Description,
        command.Breed,
        command.Colour,
        command.Size,
        command.ChipNumber,
        command.Collar,
        command.SightingOnly,
        [.. processed.Select((image, index) => new NewListingPhoto(photoIds[index], image.Width, image.Height, image.Full.Length, image.Thumb.Length))]);

    /// <summary>True or false when the database answers whether the listing is stored, <see langword="null"/> when it cannot tell.</summary>
    private async Task<bool?> WasSavedAsync(Guid userId, Guid listingId)
    {
        try
        {
            return await listings.ExistsAsync(listingId, CancellationToken.None);
        }
        catch (Exception exception)
        {
            MainLog.CreateFailed(logger, userId, exception.GetType().Name);
            return null;
        }
    }

    /// <summary>
    /// Deletes the blobs of a listing that was not saved. Best effort and independent of the request's cancellation: a failure is
    /// logged (ids only) and never changes the answer. A blob that stays behind is never served, because no row points to it.
    /// </summary>
    private async Task CleanUpAsync(Guid listingId, IReadOnlyList<Guid> photoIds)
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
