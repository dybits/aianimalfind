using FluentValidation;
using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Details;
using Main.Application.Observability;
using Main.Application.Photos;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Authors;
using Main.Domain.Listings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.Listings.Edit;

/// <summary>
/// <c>PUT /api/listings/{id}</c> (US-3). The order protects the data: validate, look at the listing (owner or 404, Active or 409, the
/// photo arithmetic) before any image is decoded, check all new files, decode them, upload them outside the transaction, then change
/// the aggregate in one transaction (the loaded row version is the concurrency token, a stale form is a 409 and the new blobs are
/// deleted again). Blobs of removed photos are deleted only after the commit, so a failed save never loses a photo.
/// </summary>
public sealed class EditListingHandler(
    IValidator<EditListingCommand> validator,
    IListingQueries queries,
    IImageProcessor images,
    IPhotoStore store,
    IUnitOfWork unitOfWork,
    IListingRepository listings,
    IAuthorDirectory authors,
    IOutbox outbox,
    IListingStateSignal signal,
    ISequentialIdGenerator ids,
    TimeProvider time,
    IOptions<ListingsOptions> options,
    ChipMatchStep chipStep,
    ChipFanOut chipFanOut,
    MainMetrics metrics,
    ILogger<EditListingHandler> logger)
{
    private static readonly TimeSpan _lookupBudget = TimeSpan.FromSeconds(3);

    private readonly PhotoIntake _intake = new(images, store, metrics, logger);

    public async Task<OperationResult<ListingDetailsView>> HandleAsync(EditListingCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var validation = await validator.ValidateAsync(command, cancellationToken);
        if (!validation.IsValid)
        {
            return OperationResult<ListingDetailsView>.Invalid(ValidationErrors.From(validation));
        }

        var early = await CheckListingAsync(command, cancellationToken);
        if (early is not null)
        {
            return early;
        }

        var checkErrors = await _intake.CheckAsync(command.NewPhotos, cancellationToken);
        if (checkErrors.Count > 0)
        {
            return OperationResult<ListingDetailsView>.Invalid(checkErrors);
        }

        (List<ProcessedImage> Images, Dictionary<string, string[]> Errors) processed;
        try
        {
            processed = await _intake.ProcessAsync(command.NewPhotos, cancellationToken);
        }
        catch (ImageProcessingBusyException)
        {
            return OperationResult<ListingDetailsView>.Unavailable(ResultCodes.ImageProcessingBusy);
        }

        if (processed.Errors.Count > 0)
        {
            return OperationResult<ListingDetailsView>.Invalid(processed.Errors);
        }

        var newPhotoIds = processed.Images.Select(_ => ids.NewId()).ToList();
        if (!await _intake.UploadAsync(command.ListingId, newPhotoIds, processed.Images, cancellationToken))
        {
            return OperationResult<ListingDetailsView>.Unavailable(ResultCodes.PhotoStoreUnavailable);
        }

        return await SaveAsync(command, newPhotoIds, processed.Images, cancellationToken);
    }

    /// <summary>
    /// The cheap look before any decoding: the listing exists and is the caller's (otherwise the one 404), is Active (otherwise 409),
    /// and the photo arithmetic works out. The authoritative checks are repeated by the aggregate under the transaction.
    /// </summary>
    private async Task<OperationResult<ListingDetailsView>?> CheckListingAsync(EditListingCommand command, CancellationToken cancellationToken)
    {
        PublicListingRow? row;
        try
        {
            row = await queries.GetPublicAsync(command.ListingId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.CreateFailed(logger, command.UserId, exception.GetType().Name);
            return OperationResult<ListingDetailsView>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        if (row is null || row.IsDeleted || row.AuthorId != command.UserId)
        {
            return OperationResult<ListingDetailsView>.NotFound();
        }

        if (row.Status != ListingStatus.Active)
        {
            return OperationResult<ListingDetailsView>.Conflict(DomainErrorCodes.ListingNotEditable);
        }

        var removeIds = command.RemovePhotoIds.Distinct().ToList();
        if (!removeIds.All(id => row.Photos.Any(photo => photo.Id == id)))
        {
            return OperationResult<ListingDetailsView>.Invalid("removePhotoIds", DomainErrorCodes.RemovePhotoIdsInvalid);
        }

        var remaining = row.Photos.Count - removeIds.Count + command.NewPhotos.Count;
        if (remaining > options.Value.MaxPhotos)
        {
            return OperationResult<ListingDetailsView>.Invalid("photos", DomainErrorCodes.PhotosTooMany);
        }

        return row.Type == ListingType.Found && remaining < 1
            ? OperationResult<ListingDetailsView>.Invalid("photos", DomainErrorCodes.PhotosFoundNeedsOne)
            : null;
    }

    private async Task<OperationResult<ListingDetailsView>> SaveAsync(
        EditListingCommand command,
        List<Guid> newPhotoIds,
        List<ProcessedImage> processed,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        Listing? updated = null;
        string? chipBefore = null;
        IReadOnlyList<Guid> removed = [];
        OperationResult<ListingDetailsView>? denied = null;

        try
        {
            await unitOfWork.RunAsync(
                async token =>
                {
                    // The operation may run again after a transient fault: start from nothing every time.
                    updated = null;
                    chipBefore = null;
                    removed = [];
                    denied = null;

                    var listing = await listings.GetForUpdateAsync(command.ListingId, token);
                    if (listing is null || listing.IsDeleted || listing.AuthorId != command.UserId)
                    {
                        denied = OperationResult<ListingDetailsView>.NotFound();
                        return false;
                    }

                    if (!listing.Version.AsSpan().SequenceEqual(command.Version))
                    {
                        denied = OperationResult<ListingDetailsView>.Conflict(DomainErrorCodes.ListingModified);
                        return false;
                    }

                    await authors.UpsertAsync(command.UserId, command.Email, now, token);

                    var before = listing.ChipNumber;
                    removed = listing.Edit(ToEdit(command, newPhotoIds, processed), now, options.Value.MaxPhotos);
                    outbox.AddListingStateChanged(listing.Id, now);

                    // A changed or cleared chip ends the old match: the counterparts of the old key publish a newer state (same transaction).
                    if (!string.Equals(before, listing.ChipNumber, StringComparison.Ordinal))
                    {
                        await chipFanOut.OnLossAsync(listing.Id, listing.Type, listing.AuthorId, before, now, token);
                    }

                    chipBefore = before;

                    await unitOfWork.SaveChangesAsync(token);
                    updated = listing;
                    return true;
                },
                cancellationToken);
        }
        catch (ListingConcurrencyException)
        {
            await _intake.CleanUpAsync(command.ListingId, newPhotoIds);
            return OperationResult<ListingDetailsView>.Conflict(DomainErrorCodes.ListingModified);
        }
        catch (AccountErasedException)
        {
            // A still-valid token of a deleted account (FEAT-010): nothing may be written, the new photos go again.
            await _intake.CleanUpAsync(command.ListingId, newPhotoIds);
            MainLog.ErasedAccountWriteRefused(logger, command.UserId, "edit");
            return OperationResult<ListingDetailsView>.Unauthorized(ResultCodes.AccountDeleted);
        }
        catch (DomainException exception)
        {
            await _intake.CleanUpAsync(command.ListingId, newPhotoIds);
            return ListingFailures.From<ListingDetailsView>(exception);
        }
        catch (OperationCanceledException)
        {
            await _intake.CleanUpAsync(command.ListingId, newPhotoIds);
            throw;
        }
        catch (Exception exception)
        {
            MainLog.CreateFailed(logger, command.UserId, exception.GetType().Name);
            return await AfterFailureAsync(command, newPhotoIds);
        }

        if (updated is null)
        {
            // A retry after a lost commit answer sees the newer row version of its own saved edit and answers 409: with new photos,
            // the stored listing tells whether the edit was in fact saved (then the person gets the fresh view and no blob is deleted).
            if (denied is { Status: ResultStatus.Conflict, Code: DomainErrorCodes.ListingModified } && newPhotoIds.Count > 0)
            {
                return await AfterFailureAsync(command, newPhotoIds, denied);
            }

            await _intake.CleanUpAsync(command.ListingId, newPhotoIds);
            return denied ?? OperationResult<ListingDetailsView>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        signal.Notify();
        // Committed: only now are the blobs of the removed photos deleted.
        await _intake.CleanUpAsync(command.ListingId, removed);
        MainLog.ListingChanged(logger, updated.Id, command.UserId, "edited");
        var chipMatchFound = chipStep.ShouldLookupAfterEdit(chipBefore, updated.ChipNumber) && await LookupChipAsync(updated);
        return OperationResult<ListingDetailsView>.Ok(ListingViews.ForAuthor(updated) with { ChipMatchFound = chipMatchFound });
    }

    /// <summary>The redirect decision after the commit (FEAT-017 US-3): never throws, never delays long, never fails the request (BR-3).</summary>
    private async Task<bool> LookupChipAsync(Listing updated)
    {
        using var budget = new CancellationTokenSource(_lookupBudget, time);
        try
        {
            return await chipStep.LookupAsync(updated, budget.Token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// A failure with an unclear outcome (for example the connection dropped while the commit was answered). If new photos were
    /// uploaded, the stored listing tells whether the save happened: if it did, its photos stay and the person gets the fresh view;
    /// if it did not, the new blobs go; if that cannot be told either, nothing is deleted (an unreferenced blob is never served).
    /// </summary>
    private async Task<OperationResult<ListingDetailsView>> AfterFailureAsync(
        EditListingCommand command,
        List<Guid> newPhotoIds,
        OperationResult<ListingDetailsView>? notSaved = null)
    {
        if (newPhotoIds.Count == 0)
        {
            return OperationResult<ListingDetailsView>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        try
        {
            var row = await queries.GetPublicAsync(command.ListingId, CancellationToken.None);
            var saved = row is not null && row.Photos.Any(photo => newPhotoIds.Contains(photo.Id));
            if (saved)
            {
                signal.Notify();
                var authorOnly = await queries.GetAuthorOnlyAsync(command.ListingId, command.UserId, CancellationToken.None);
                if (authorOnly is not null)
                {
                    MainLog.ListingChanged(logger, command.ListingId, command.UserId, "edited");
                    return OperationResult<ListingDetailsView>.Ok(ListingViews.ForAuthor(row!, authorOnly) with { ChipMatchFound = false });
                }
            }
            else
            {
                await _intake.CleanUpAsync(command.ListingId, newPhotoIds);
                if (notSaved is not null)
                {
                    return notSaved;
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.CreateFailed(logger, command.UserId, exception.GetType().Name);
        }

        return OperationResult<ListingDetailsView>.Unavailable(ResultCodes.DatabaseUnavailable);
    }

    private static ListingEdit ToEdit(EditListingCommand command, List<Guid> newPhotoIds, List<ProcessedImage> processed) => new(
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
        command.RemovePhotoIds,
        [.. processed.Select((image, index) => new NewListingPhoto(newPhotoIds[index], image.Width, image.Height, image.Full.Length, image.Thumb.Length))],
        command.WhereNow,
        command.WhereNowName);
}
