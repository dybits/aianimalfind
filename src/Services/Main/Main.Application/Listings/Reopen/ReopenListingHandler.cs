using Main.Application.Abstractions;
using Main.Application.Listings.Details;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.Listings.Reopen;

/// <summary><c>POST /api/listings/{id}/reopen</c>: the author brings a Closed listing back (US-3). A Removed listing cannot be reopened.</summary>
/// <param name="UserId">The token <c>sub</c>; must be the author, otherwise the answer is 404.</param>
/// <param name="ListingId">The listing from the route.</param>
public sealed record ReopenListingCommand(Guid UserId, Guid ListingId);

/// <summary>
/// Reopens the listing under the author's quota lock: an Active listing counts against the cap of 20 again, and the check and the
/// change must not race with another request of the same user (US-8/S1).
/// </summary>
public sealed class ReopenListingHandler(
    IUnitOfWork unitOfWork,
    IListingRepository listings,
    IQuotaCounter quota,
    IOutbox outbox,
    IListingStateSignal signal,
    TimeProvider time,
    IOptions<ListingsOptions> options,
    ILogger<ReopenListingHandler> logger)
{
    private static readonly TimeSpan _dailyWindow = TimeSpan.FromHours(24);

    public async Task<OperationResult<ListingDetailsView>> HandleAsync(ReopenListingCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var now = time.GetUtcNow();
        Listing? reopened = null;
        OperationResult<ListingDetailsView>? denied = null;
        var attempts = 0;

        try
        {
            await unitOfWork.RunAsync(
                async token =>
                {
                    attempts++;
                    reopened = null;
                    denied = null;

                    if (!await unitOfWork.AcquireUserQuotaLockAsync(command.UserId, token))
                    {
                        denied = OperationResult<ListingDetailsView>.Conflict(ResultCodes.TryAgain);
                        return false;
                    }

                    var listing = await listings.GetForUpdateAsync(command.ListingId, token);
                    if (listing is null || listing.IsDeleted || listing.AuthorId != command.UserId)
                    {
                        denied = OperationResult<ListingDetailsView>.NotFound();
                        return false;
                    }

                    if (attempts > 1 && listing.Status == ListingStatus.Active)
                    {
                        // A retry after a lost commit answer: the reopen is already stored, which is what was asked for.
                        reopened = listing;
                        return false;
                    }

                    // The state rule first: a listing that is not Closed answers listing-not-closed whatever the cap says.
                    listing.Reopen(now);

                    var counts = await quota.GetAsync(command.UserId, now - _dailyWindow, token);
                    if (counts.ActiveCount >= options.Value.ActiveLimit)
                    {
                        denied = OperationResult<ListingDetailsView>.Conflict(ResultCodes.ActiveListingLimit);
                        return false;
                    }

                    outbox.AddListingStateChanged(listing.Id, now);
                    await unitOfWork.SaveChangesAsync(token);
                    reopened = listing;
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

        if (reopened is null)
        {
            return denied ?? OperationResult<ListingDetailsView>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        signal.Notify();
        MainLog.ListingChanged(logger, reopened.Id, command.UserId, "reopened");
        return OperationResult<ListingDetailsView>.Ok(ListingViews.ForAuthor(reopened));
    }
}
