using FluentValidation;
using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.ContactRequests.Expiry;
using Main.Application.Email;
using Main.Application.Listings.ChipMatching;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Authors;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Main.Domain.Matching;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.Listings.Matches;

/// <summary>
/// <c>POST /api/listings/{id}/matches/{counterpartId}/confirmation</c> (FEAT-029, ADR-0040): the author confirms "this is my pet" and a contact request of origin
/// <see cref="ContactRequestOrigin.MatchConfirmation"/> goes to the author of the matched listing, together with the feedback row <c>MatchConfirmations</c>. The order is
/// fixed and tested (02-architecture.md section 3.1). Outside the transaction (read only, no lock): validate, own Active listing, dismissed, the current-match test (same as
/// the dismissal; the blob is read only for an AI match and never after a lock is taken). Inside one transaction under the caller's quota lock: erased account, listing locks,
/// the facts of both listings, the dismissal again, the pair rules (<see cref="MatchContactRules"/>, the same rule that sets the card state), the daily limit shared with
/// <c>POST /api/contact-requests</c>, then the request, its e-mail row and the feedback row in one save. After the commit the mail dispatcher and the expiry worker are signalled.
/// </summary>
public sealed class ConfirmMatchHandler(
    IValidator<ConfirmMatchCommand> validator,
    IListingQueries listings,
    IChipMatchQueries chipQueries,
    IAiResultsReader results,
    IMatchDismissals dismissals,
    IMatchConfirmations confirmations,
    IUnitOfWork unitOfWork,
    IContactRequestRepository requests,
    IContactRequestQueries queries,
    IAuthorDirectory authors,
    IEmailOutboxWriter mails,
    IEmailDispatchSignal signal,
    IContactRequestExpirySignal expirySignal,
    ISequentialIdGenerator ids,
    TimeProvider time,
    IOptions<ContactRequestsOptions> options,
    MainMetrics metrics,
    ILogger<ConfirmMatchHandler> logger)
{
    private const string Operation = "match-confirm";

    public async Task<OperationResult<MatchConfirmationResult>> HandleAsync(ConfirmMatchCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var validation = await validator.ValidateAsync(command, cancellationToken);
        if (!validation.IsValid)
        {
            return OperationResult<MatchConfirmationResult>.Invalid(ValidationErrors.From(validation));
        }

        var limits = options.Value;
        var now = time.GetUtcNow();
        var listingId = command.ListingId;
        var counterpartId = command.CounterpartListingId;

        MatchConfirmationKind kind;
        try
        {
            var (own, failure) = await MatchCards.OwnActiveListingAsync<MatchConfirmationResult>(listings, command.UserId, listingId, cancellationToken);
            if (own is null)
            {
                return Refused(command.UserId, failure!);
            }

            if ((await dismissals.GetDismissedAsync(listingId, [counterpartId], cancellationToken)).Contains(counterpartId))
            {
                return Refused(command.UserId, OperationResult<MatchConfirmationResult>.Conflict(ResultCodes.MatchDismissed));
            }

            // The same current-match test as the dismissal: a live chip match, else the listing's result document. It runs before any fact about the counterpart is read, so an arbitrary id can never be probed.
            if (await chipQueries.IsLiveChipMatchAsync(listingId, counterpartId, cancellationToken))
            {
                kind = MatchConfirmationKind.Chip;
            }
            else
            {
                var read = await results.ReadMatchesAsync(listingId, cancellationToken);
                if (read.Status != AiResultsStatus.Read || read.Document is null || !read.Document.Matches.Any(match => match.CounterpartListingId == counterpartId))
                {
                    return Refused(command.UserId, OperationResult<MatchConfirmationResult>.NotFound(ResultCodes.MatchNotFound));
                }

                kind = MatchConfirmationKind.Ai;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return Refused(command.UserId, OperationResult<MatchConfirmationResult>.Unavailable(ResultCodes.DatabaseUnavailable));
        }

        var kindTag = kind == MatchConfirmationKind.Chip ? "chip" : "ai";
        ContactRequest? created = null;
        MatchConfirmationResult? answer = null;
        var resent = false;
        OperationResult<MatchConfirmationResult>? denied = null;
        var materialised = false;

        try
        {
            await unitOfWork.RunAsync(
                async token =>
                {
                    // The operation may run again after a transient fault: start from nothing every time.
                    created = null;
                    answer = null;
                    resent = false;
                    denied = null;
                    materialised = false;

                    if (!await unitOfWork.AcquireUserQuotaLockAsync(command.UserId, token))
                    {
                        denied = OperationResult<MatchConfirmationResult>.Conflict(ResultCodes.TryAgain);
                        return false;
                    }

                    // An erased account throws here (401): its token must not write anything.
                    await authors.UpsertAsync(command.UserId, command.Email, now, token);

                    // Same lock as every other contact write about a listing: both listings, in id order, after the user lock.
                    foreach (var lockId in new[] { listingId, counterpartId }.Order())
                    {
                        if (!await unitOfWork.AcquireListingContactLockAsync(lockId, token))
                        {
                            denied = OperationResult<MatchConfirmationResult>.Conflict(ResultCodes.TryAgain);
                            return false;
                        }
                    }

                    var facts = (await queries.GetListingFactsAsync([counterpartId, listingId], token)).ToDictionary(fact => fact.Id);
                    if (!facts.TryGetValue(counterpartId, out var counterpart) || !counterpart.IsAvailable || counterpart.AuthorErased || counterpart.AuthorId == command.UserId)
                    {
                        denied = OperationResult<MatchConfirmationResult>.Conflict(ResultCodes.ListingNotContactable);
                        return false;
                    }

                    if (!facts.TryGetValue(listingId, out var ownFacts) || !ownFacts.IsAvailable || ownFacts.AuthorId != command.UserId)
                    {
                        denied = OperationResult<MatchConfirmationResult>.Conflict(DomainErrorCodes.ListingNotActive);
                        return false;
                    }

                    // A dismissal that committed between the first look and the lock wins (the dismissal handler re-checks the confirmation under the same lock).
                    if ((await dismissals.GetDismissedAsync(listingId, [counterpartId], token)).Contains(counterpartId))
                    {
                        denied = OperationResult<MatchConfirmationResult>.Conflict(ResultCodes.MatchDismissed);
                        return false;
                    }

                    var existing = await confirmations.GetAsync(listingId, counterpartId, token);
                    var pair = await requests.GetPairForUpdateAsync(command.UserId, counterpartId, now - limits.Cooldown, token);
                    foreach (var earlier in pair)
                    {
                        if (ContactRequestExpiry.MaterialiseIfDue(earlier, now, mails))
                        {
                            MainLog.ContactRequestExpired(logger, earlier.Id);
                            materialised = true;
                        }
                    }

                    // The overdue expiry (UPDATE + its mail row) is flushed on its own before an INSERT, as in CreateContactRequestHandler.
                    if (materialised)
                    {
                        await unitOfWork.SaveChangesAsync(token);
                    }

                    var reverse = (await queries.GetMatchContactFactsAsync(command.UserId, listingId, [counterpartId], now, limits.Cooldown, token)).GetValueOrDefault(counterpartId, MatchContactFacts.None).Reverse;
                    var evaluation = MatchContactRules.Evaluate(existing?.ConfirmedAt, new MatchContactFacts([.. pair.Select(ContactRequestExpiry.Entry)], reverse), now, limits.Cooldown);

                    switch (evaluation.Decision)
                    {
                        case MatchContactDecision.AlreadyConfirmed:
                            answer = new MatchConfirmationResult(
                                MatchConfirmationStatus.AlreadyConfirmed,
                                SharedOrOpenRequestId(pair, reverse, now),
                                existing!.ConfirmedAt,
                                null);
                            return materialised;
                        case MatchContactDecision.AlreadyShared:
                            denied = OperationResult<MatchConfirmationResult>.Conflict(ResultCodes.ContactAlreadyShared);
                            return materialised;
                        case MatchContactDecision.RequestReceived:
                            denied = OperationResult<MatchConfirmationResult>.Conflict(ResultCodes.MatchRequestReceived, evaluation.ReceivedRequestId!.Value);
                            return materialised;
                        case MatchContactDecision.RequestOpen:
                            denied = OperationResult<MatchConfirmationResult>.Conflict(ResultCodes.ContactRequestOpen);
                            return materialised;
                        case MatchContactDecision.CoolDown:
                            denied = OperationResult<MatchConfirmationResult>.Conflict(ResultCodes.ContactCooldown, evaluation.AvailableAgainAt!.Value);
                            return materialised;
                    }

                    var usage = await queries.GetUsageAsync(command.UserId, now - ContactRequestsOptions.DailyWindow, token);
                    if (usage.Count >= limits.DailyLimit)
                    {
                        var availableAgainAt = (usage.Oldest ?? now) + ContactRequestsOptions.DailyWindow;
                        var wait = availableAgainAt - now;
                        denied = OperationResult<MatchConfirmationResult>.TooManyRequests(
                            ResultCodes.ContactDailyLimit,
                            wait > TimeSpan.Zero ? wait : TimeSpan.FromSeconds(1),
                            availableAgainAt > now ? availableAgainAt : now.AddSeconds(1));
                        return materialised;
                    }

                    var request = ContactRequest.Create(
                        ids.NewId(),
                        ContactRequestOrigin.MatchConfirmation,
                        counterpartId,
                        counterpart.AuthorId,
                        command.UserId,
                        [listingId],
                        (byte)limits.MatchConsentVersion,
                        now,
                        limits.Lifetime,
                        limits.MaxAttachments);
                    requests.Add(request);
                    mails.Queue(EmailKind.ContactRequested, request.AuthorId, null, request.Id, now);

                    // The feedback row keeps the first confirmation: a later request after the cool-down only adds a request.
                    if (existing is null)
                    {
                        existing = MatchConfirmation.Create(listingId, counterpartId, kind, now);
                        confirmations.Add(existing);
                    }
                    else
                    {
                        resent = true;
                    }

                    await unitOfWork.SaveChangesAsync(token);
                    created = request;
                    answer = new MatchConfirmationResult(MatchConfirmationStatus.Sent, request.Id, existing.ConfirmedAt, request.ExpiresAt);
                    return true;
                },
                cancellationToken);
        }
        catch (AccountErasedException)
        {
            MainLog.ErasedAccountWriteRefused(logger, command.UserId, Operation);
            return Refused(command.UserId, OperationResult<MatchConfirmationResult>.Unauthorized(ResultCodes.AccountDeleted));
        }
        catch (DomainException exception)
        {
            return OperationResult<MatchConfirmationResult>.Invalid(exception.Field, exception.Code);
        }
        catch (UniqueConstraintViolationException)
        {
            // Backstop only (the user lock already serialises two confirmations): another confirmation or request of the pair got there first.
            return await AfterRaceAsync(command, kindTag, cancellationToken);
        }
        catch (ListingConcurrencyException)
        {
            return Refused(command.UserId, OperationResult<MatchConfirmationResult>.Conflict(ResultCodes.TryAgain));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return Refused(command.UserId, OperationResult<MatchConfirmationResult>.Unavailable(ResultCodes.DatabaseUnavailable));
        }

        if (created is null)
        {
            // A refusal or a repeat that stored an overdue expiry still committed it: wake the dispatcher for its "not accepted" mail.
            if (materialised)
            {
                signal.Notify();
            }

            if (answer is not null)
            {
                metrics.MatchConfirmation(kindTag, "repeat");
                MainLog.MatchConfirmRepeat(logger, listingId, counterpartId);
                return OperationResult<MatchConfirmationResult>.Ok(answer);
            }

            return denied is not null ? Refused(command.UserId, denied) : OperationResult<MatchConfirmationResult>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        // Committed: wake the dispatcher and the expiry worker (both sleep while they have nothing to do) and report.
        signal.Notify();
        expirySignal.Notify();
        var outcome = resent ? "resent" : "stored";
        metrics.ContactRequestCreated("match");
        metrics.MatchConfirmation(kindTag, outcome);
        MainLog.MatchConfirmed(logger, listingId, counterpartId, created.Id, kindTag, outcome);
        return OperationResult<MatchConfirmationResult>.Created(answer!);
    }

    /// <summary>The request a repeat answer points at: the caller's Accepted or still Open one, else the other person's accepted one.</summary>
    private static Guid? SharedOrOpenRequestId(IReadOnlyList<ContactRequest> pair, IReadOnlyList<ReverseRequestFact> reverse, DateTimeOffset now) =>
        pair.Where(request => request.Status == ContactRequestStatus.Accepted).Select(request => (Guid?)request.Id).FirstOrDefault()
        ?? pair.Where(request => request.IsOpenAt(now)).OrderByDescending(request => request.CreatedAt).Select(request => (Guid?)request.Id).FirstOrDefault()
        ?? reverse.Where(request => request.Status == ContactRequestStatus.Accepted).Select(request => (Guid?)request.RequestId).FirstOrDefault();

    /// <summary>After a unique violation: the confirmation row is there, so it was a repeat (200); otherwise it was a plain request that got there first.</summary>
    private async Task<OperationResult<MatchConfirmationResult>> AfterRaceAsync(ConfirmMatchCommand command, string kindTag, CancellationToken cancellationToken)
    {
        try
        {
            var row = await confirmations.GetAsync(command.ListingId, command.CounterpartListingId, cancellationToken);
            if (row is not null)
            {
                metrics.MatchConfirmation(kindTag, "repeat");
                MainLog.MatchConfirmRepeat(logger, command.ListingId, command.CounterpartListingId);
                return OperationResult<MatchConfirmationResult>.Ok(new MatchConfirmationResult(MatchConfirmationStatus.AlreadyConfirmed, null, row.ConfirmedAt, null));
            }

            return Refused(command.UserId, OperationResult<MatchConfirmationResult>.Conflict(ResultCodes.ContactRequestOpen));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return Refused(command.UserId, OperationResult<MatchConfirmationResult>.Unavailable(ResultCodes.DatabaseUnavailable));
        }
    }

    private OperationResult<MatchConfirmationResult> Refused(Guid userId, OperationResult<MatchConfirmationResult> result)
    {
        var code = result.Code ?? ResultCodes.ListingNotFound;
        metrics.MatchConfirmRefused(code);
        MainLog.MatchConfirmRefused(logger, userId, code);
        return result;
    }
}
