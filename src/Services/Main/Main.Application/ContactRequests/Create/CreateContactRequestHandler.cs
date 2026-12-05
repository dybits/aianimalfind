using FluentValidation;
using Main.Application.Abstractions;
using Main.Application.ContactRequests.Expiry;
using Main.Application.Email;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Authors;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.ContactRequests.Create;

/// <summary>
/// <c>POST /api/contact-requests</c> (US-1, design sections 3 and 6). Everything happens in one transaction under the requester's quota
/// lock (the lock that serialises a person's writes, so two parallel sends cannot both pass the limits): refresh the requester's address
/// snapshot from the token (an erased account answers 401), check the target and the attached listings, store the expiry of an overdue
/// request of the same pair, apply the repeat rules and the daily limit, and insert the request, its attachments and the
/// <c>ContactRequested</c> e-mail row. After the commit the e-mail dispatcher is signalled. The order is deliberate and tested.
/// </summary>
public sealed class CreateContactRequestHandler(
    IValidator<CreateContactRequestCommand> validator,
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
    ILogger<CreateContactRequestHandler> logger)
{
    public async Task<OperationResult<ContactRequestCreated>> HandleAsync(CreateContactRequestCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var validation = await validator.ValidateAsync(command, cancellationToken);
        if (!validation.IsValid)
        {
            return OperationResult<ContactRequestCreated>.Invalid(ValidationErrors.From(validation));
        }

        var limits = options.Value;
        var now = time.GetUtcNow();
        ContactRequest? created = null;
        OperationResult<ContactRequestCreated>? denied = null;
        var materialised = false;

        try
        {
            await unitOfWork.RunAsync(
                async token =>
                {
                    // The operation may run again after a transient fault: start from nothing every time.
                    created = null;
                    denied = null;
                    materialised = false;

                    if (!await unitOfWork.AcquireUserQuotaLockAsync(command.UserId, token))
                    {
                        denied = OperationResult<ContactRequestCreated>.Conflict(ResultCodes.TryAgain);
                        return false;
                    }

                    // An erased account throws here (401): its token must not write anything.
                    await authors.UpsertAsync(command.UserId, command.Email, now, token);

                    // Serialise with the target (or an attached listing) leaving Active: close / delete / remove take the same lock before they
                    // cancel, so the facts read below are the state after any such change that came first. Always after the user lock, in id order.
                    foreach (var listingId in new[] { command.ListingId }.Concat(command.AttachedListingIds!).Distinct().Order())
                    {
                        if (!await unitOfWork.AcquireListingContactLockAsync(listingId, token))
                        {
                            denied = OperationResult<ContactRequestCreated>.Conflict(ResultCodes.TryAgain);
                            return false;
                        }
                    }

                    var attachedIds = command.AttachedListingIds!;
                    var facts = (await queries.GetListingFactsAsync([command.ListingId, .. attachedIds], token)).ToDictionary(fact => fact.Id);

                    if (!facts.TryGetValue(command.ListingId, out var target) || !target.IsAvailable || target.AuthorErased)
                    {
                        denied = OperationResult<ContactRequestCreated>.Conflict(ResultCodes.ListingNotContactable);
                        return false;
                    }

                    if (target.AuthorId == command.UserId)
                    {
                        denied = OperationResult<ContactRequestCreated>.Conflict(ResultCodes.OwnListing);
                        return false;
                    }

                    // One code for "not yours", "not Active" and "deleted": it must not tell which (no oracle on other people's listings).
                    if (attachedIds.Any(id => !facts.TryGetValue(id, out var fact) || !fact.IsAvailable || fact.AuthorId != command.UserId))
                    {
                        denied = OperationResult<ContactRequestCreated>.Conflict(ResultCodes.AttachmentNotEligible);
                        return false;
                    }

                    // An overdue Open request of this pair is stored as Expired first, so it cannot count as open.
                    var pair = await requests.GetPairForUpdateAsync(command.UserId, command.ListingId, now - limits.Cooldown, token);
                    foreach (var earlier in pair)
                    {
                        if (ContactRequestExpiry.MaterialiseIfDue(earlier, now, mails))
                        {
                            MainLog.ContactRequestExpired(logger, earlier.Id);
                            materialised = true;
                        }
                    }

                    // Flush the expiry (UPDATE + its mail row) on its own before anything is inserted: the new Open row would otherwise
                    // meet the filtered unique index (Status = 1) while the old one is still Open, and EF does not order an UPDATE of the
                    // filter column before an INSERT. Same transaction.
                    if (materialised)
                    {
                        await unitOfWork.SaveChangesAsync(token);
                    }

                    var decision = PairRules.Evaluate(pair.Select(ContactRequestExpiry.Entry), now, limits.Cooldown);
                    denied = decision.Outcome switch
                    {
                        PairOutcome.AlreadyShared => OperationResult<ContactRequestCreated>.Conflict(ResultCodes.ContactAlreadyShared),
                        PairOutcome.RequestOpen => OperationResult<ContactRequestCreated>.Conflict(ResultCodes.ContactRequestOpen),
                        PairOutcome.CoolDown => OperationResult<ContactRequestCreated>.Conflict(ResultCodes.ContactCooldown, decision.AvailableAgainAt!.Value),
                        _ => null,
                    };
                    if (denied is not null)
                    {
                        // A refusal still commits what was stored as expired (and its "not accepted" mail).
                        return materialised;
                    }

                    var usage = await queries.GetUsageAsync(command.UserId, now - ContactRequestsOptions.DailyWindow, token);
                    if (usage.Count >= limits.DailyLimit)
                    {
                        var availableAgainAt = (usage.Oldest ?? now) + ContactRequestsOptions.DailyWindow;
                        var wait = availableAgainAt - now;
                        denied = OperationResult<ContactRequestCreated>.TooManyRequests(
                            ResultCodes.ContactDailyLimit,
                            wait > TimeSpan.Zero ? wait : TimeSpan.FromSeconds(1),
                            availableAgainAt > now ? availableAgainAt : now.AddSeconds(1));
                        return materialised;
                    }

                    var request = ContactRequest.Create(
                        ids.NewId(),
                        ContactRequestOrigin.ListingContact,
                        command.ListingId,
                        target.AuthorId,
                        command.UserId,
                        attachedIds,
                        (byte)command.ConsentVersion,
                        now,
                        limits.Lifetime,
                        limits.MaxAttachments);
                    requests.Add(request);
                    mails.Queue(EmailKind.ContactRequested, request.AuthorId, null, request.Id, now);

                    await unitOfWork.SaveChangesAsync(token);
                    created = request;
                    return true;
                },
                cancellationToken);
        }
        catch (AccountErasedException)
        {
            MainLog.ErasedAccountWriteRefused(logger, command.UserId, "contact-request");
            return Refused(command.UserId, OperationResult<ContactRequestCreated>.Unauthorized(ResultCodes.AccountDeleted), ResultCodes.AccountDeleted);
        }
        catch (DomainException exception)
        {
            return OperationResult<ContactRequestCreated>.Invalid(exception.Field, exception.Code);
        }
        catch (UniqueConstraintViolationException)
        {
            // The unique index of open requests (BR-3) refused a second one: another request got there first. The e-mail de-duplication
            // index is the other unique index in this transaction and cannot fire first: the same save rolled back both.
            return Refused(command.UserId, OperationResult<ContactRequestCreated>.Conflict(ResultCodes.ContactRequestOpen), ResultCodes.ContactRequestOpen);
        }
        catch (ListingConcurrencyException)
        {
            // An earlier request of the pair was changed by someone else while it was being stored as Expired: ask the person to try again.
            return Refused(command.UserId, OperationResult<ContactRequestCreated>.Conflict(ResultCodes.TryAgain), ResultCodes.TryAgain);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.ContactRequestFailed(logger, command.UserId, exception.GetType().Name);
            return OperationResult<ContactRequestCreated>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        if (created is null)
        {
            if (materialised && denied is not null)
            {
                signal.Notify();
            }

            if (denied is { Code: { } code })
            {
                return Refused(command.UserId, denied, code);
            }

            return denied ?? OperationResult<ContactRequestCreated>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        // Committed: wake the dispatcher and the expiry worker (both sleep while they have nothing to do) and report.
        signal.Notify();
        expirySignal.Notify();
        metrics.ContactRequestCreated("listing");
        MainLog.ContactRequestCreated(logger, created.Id, command.UserId, created.TargetListingId, created.Attachments.Count);
        return OperationResult<ContactRequestCreated>.Created(new ContactRequestCreated(created.Id, ContactStatusView.Open, created.CreatedAt, created.ExpiresAt));
    }

    private OperationResult<ContactRequestCreated> Refused(Guid userId, OperationResult<ContactRequestCreated> result, string code)
    {
        metrics.ContactRequestRefused(code);
        MainLog.ContactRequestRefused(logger, userId, code);
        return result;
    }
}
