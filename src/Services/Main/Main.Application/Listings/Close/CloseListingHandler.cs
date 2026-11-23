using FluentValidation;
using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Details;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Microsoft.Extensions.Logging;

namespace Main.Application.Listings.Close;

/// <summary><c>POST /api/listings/{id}/close</c>: the author closes an Active listing with a reason (US-3).</summary>
/// <param name="UserId">The token <c>sub</c>; must be the author, otherwise the answer is 404.</param>
/// <param name="ListingId">The listing from the route.</param>
/// <param name="Reason">Why the listing is closed.</param>
public sealed record CloseListingCommand(Guid UserId, Guid ListingId, CloseReason Reason);

/// <summary>Validates <see cref="CloseListingCommand"/>: the reason must be one of the four.</summary>
public sealed class CloseListingValidator : AbstractValidator<CloseListingCommand>
{
    public CloseListingValidator()
    {
        RuleFor(command => command.Reason).IsInEnum().OverridePropertyName("reason").WithMessage(DomainErrorCodes.ReasonInvalid);
    }
}

/// <summary>
/// Closes the listing inside one transaction. Someone else's, a deleted and an unknown listing all answer 404; a listing that is not
/// Active answers 409 <c>listing-not-active</c>; the Open contact requests about the listing (and those that attached it) are cancelled in the same transaction (FEAT-011); a stale concurrent change is retried by the caller (409 <c>listing-modified</c>).
/// </summary>
public sealed class CloseListingHandler(
    IValidator<CloseListingCommand> validator,
    IUnitOfWork unitOfWork,
    IListingRepository listings,
    IContactRequestLifecycle contactRequests,
    IOutbox outbox,
    IListingStateSignal signal,
    ChipFanOut chipFanOut,
    TimeProvider time,
    ILogger<CloseListingHandler> logger)
{
    public async Task<OperationResult<ListingDetailsView>> HandleAsync(CloseListingCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var validation = await validator.ValidateAsync(command, cancellationToken);
        if (!validation.IsValid)
        {
            return OperationResult<ListingDetailsView>.Invalid(ValidationErrors.From(validation));
        }

        var now = time.GetUtcNow();
        Listing? closed = null;
        OperationResult<ListingDetailsView>? denied = null;
        var attempts = 0;
        var contactOutcome = default(ContactLifecycleOutcome);

        try
        {
            await unitOfWork.RunAsync(
                async token =>
                {
                    attempts++;
                    closed = null;
                    denied = null;
                    contactOutcome = default;

                    var listing = await listings.GetForUpdateAsync(command.ListingId, token);
                    if (listing is null || listing.IsDeleted || listing.AuthorId != command.UserId)
                    {
                        denied = OperationResult<ListingDetailsView>.NotFound();
                        return false;
                    }

                    if (attempts > 1 && listing.Status == ListingStatus.Closed && listing.CloseReason == command.Reason)
                    {
                        // A retry after a lost commit answer: the close is already stored, which is what was asked for.
                        closed = listing;
                        return false;
                    }

                    listing.Close(command.Reason, now);
                    contactOutcome = await contactRequests.OnListingLeftActiveAsync(listing.Id, now, ownerDeleted: false, token);
                    outbox.AddListingStateChanged(listing.Id, now);

                    // The listing is no counterpart any more: the other side of a chip match publishes a newer state (same transaction).
                    await chipFanOut.OnLossAsync(listing.Id, listing.Type, listing.AuthorId, listing.ChipNumber, now, token);
                    await unitOfWork.SaveChangesAsync(token);
                    closed = listing;
                    return true;
                },
                cancellationToken);
        }
        catch (DomainException exception)
        {
            return ListingFailures.From<ListingDetailsView>(exception);
        }
        catch (ListingConcurrencyException)
        {
            return OperationResult<ListingDetailsView>.Conflict(DomainErrorCodes.ListingModified);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.CreateFailed(logger, command.UserId, exception.GetType().Name);
            return OperationResult<ListingDetailsView>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        if (closed is null)
        {
            return denied ?? OperationResult<ListingDetailsView>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        contactRequests.Committed(contactOutcome);
        signal.Notify();
        MainLog.ListingChanged(logger, closed.Id, command.UserId, "closed");
        return OperationResult<ListingDetailsView>.Ok(ListingViews.ForAuthor(closed));
    }
}
