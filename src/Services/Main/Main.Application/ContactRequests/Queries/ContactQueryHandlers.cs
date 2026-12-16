using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain.ContactRequests;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.ContactRequests.Queries;

/// <summary>
/// <c>GET /api/listings/{id}/contact-eligibility</c> (US-1): which button the listing page shows. It never answers 404: a public listing
/// id reveals nothing more than the public page, and every other state is derived from the caller's own data. The states come from the
/// same pure rules the send handler applies, so the button and the refusal agree.
/// </summary>
public sealed class GetContactEligibilityHandler(
    IContactRequestQueries queries,
    TimeProvider time,
    IOptions<ContactRequestsOptions> options,
    ILogger<GetContactEligibilityHandler> logger)
{
    /// <summary>The most own listings the form offers (the Active cap is lower, so this never cuts anything).</summary>
    internal const int MaxEligibleListings = 50;

    public async Task<OperationResult<ContactEligibility>> HandleAsync(Guid userId, Guid listingId, bool emailVerified, CancellationToken cancellationToken)
    {
        var limits = options.Value;
        var now = time.GetUtcNow();

        try
        {
            if (await queries.IsAccountErasedAsync(userId, cancellationToken))
            {
                return OperationResult<ContactEligibility>.Unauthorized(ResultCodes.AccountDeleted);
            }

            var found = await queries.GetListingFactsAsync([listingId], cancellationToken);
            var target = found.Count > 0 ? found[0] : null;
            if (target is null || !target.IsAvailable || target.AuthorErased)
            {
                return State(limits.DailyLimit, ContactEligibilityState.NotContactable);
            }

            if (target.AuthorId == userId)
            {
                return State(limits.DailyLimit, ContactEligibilityState.OwnListing);
            }

            // FEAT-013: an unverified caller can neither send nor accept; this is decided before every other state of the caller's own data.
            if (!emailVerified)
            {
                return State(limits.DailyLimit, ContactEligibilityState.EmailNotVerified);
            }

            var pair = PairRules.Evaluate(await queries.GetPairEntriesAsync(userId, listingId, now - limits.Cooldown, cancellationToken), now, limits.Cooldown);
            switch (pair.Outcome)
            {
                case PairOutcome.AlreadyShared:
                    return State(limits.DailyLimit, ContactEligibilityState.AlreadyShared);
                case PairOutcome.RequestOpen:
                    return State(limits.DailyLimit, ContactEligibilityState.RequestOpen, openSentAt: pair.OpenSentAt);
                case PairOutcome.CoolDown:
                    return State(limits.DailyLimit, ContactEligibilityState.CoolDown, availableAgainAt: pair.AvailableAgainAt);
            }

            var usage = await queries.GetUsageAsync(userId, now - ContactRequestsOptions.DailyWindow, cancellationToken);
            if (usage.Count >= limits.DailyLimit)
            {
                return State(limits.DailyLimit, ContactEligibilityState.DailyLimit, availableAgainAt: (usage.Oldest ?? now) + ContactRequestsOptions.DailyWindow);
            }

            var cards = await queries.GetOwnActiveCardsAsync(userId, MaxEligibleListings, cancellationToken);
            return cards.Count == 0
                ? State(limits.DailyLimit, ContactEligibilityState.NoEligibleListing)
                : OperationResult<ContactEligibility>.Ok(new ContactEligibility(
                    ContactEligibilityState.Available,
                    null,
                    null,
                    [.. cards.Select(ContactRequestViewMapper.Card)],
                    limits.DailyLimit));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.ContactRequestFailed(logger, userId, exception.GetType().Name);
            return OperationResult<ContactEligibility>.Unavailable(ResultCodes.DatabaseUnavailable);
        }
    }

    private static OperationResult<ContactEligibility> State(
        int dailyLimit,
        ContactEligibilityState state,
        DateTimeOffset? openSentAt = null,
        DateTimeOffset? availableAgainAt = null) =>
        OperationResult<ContactEligibility>.Ok(new ContactEligibility(state, openSentAt, availableAgainAt, [], dailyLimit));
}

/// <summary>The list of the caller's received or sent requests.</summary>
/// <param name="UserId">The token <c>sub</c>: the lists are always the caller's own.</param>
/// <param name="Box"><c>received</c> or <c>sent</c>.</param>
/// <param name="Page">1 to 1000; <see langword="null"/> means the first page.</param>
public sealed record ListMyContactRequestsQuery(Guid UserId, string? Box, int? Page);

/// <summary><c>GET /api/my/contact-requests?box=&amp;page=</c> (US-2): a page of 20, open in effect first, then newest first, per the viewer's vocabulary.</summary>
public sealed class ListMyContactRequestsHandler(
    IContactRequestQueries queries,
    TimeProvider time,
    ILogger<ListMyContactRequestsHandler> logger)
{
    public const int PageSize = 20;
    public const int MaxPage = 1000;

    public async Task<OperationResult<ContactRequestPage>> HandleAsync(ListMyContactRequestsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (!TryParseBox(query.Box, out var box))
        {
            return OperationResult<ContactRequestPage>.Invalid("box", "box.invalid");
        }

        var page = query.Page ?? 1;
        if (page is < 1 or > MaxPage)
        {
            return OperationResult<ContactRequestPage>.Invalid("page", "page.invalid");
        }

        try
        {
            if (await queries.IsAccountErasedAsync(query.UserId, cancellationToken))
            {
                return OperationResult<ContactRequestPage>.Unauthorized(ResultCodes.AccountDeleted);
            }

            var now = time.GetUtcNow();
            var rows = await queries.GetPageAsync(query.UserId, box, page, PageSize, now, cancellationToken);
            var accepted = rows.Items.Where(row => ContactRequestViewMapper.Effective(row.Status, row.ExpiresAt, now) == ContactRequestStatus.Accepted).Select(row => row.Id).ToList();
            var delivery = accepted.Count == 0 ? null : await queries.GetEmailDeliveryAsync(accepted, query.UserId, cancellationToken);
            return OperationResult<ContactRequestPage>.Ok(new ContactRequestPage(
                [.. rows.Items.Select(row => ContactRequestViewMapper.ListItem(row, box, now, ContactRequestViewMapper.DeliveryOf(delivery, row.Id)))],
                page,
                PageSize,
                rows.Total));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.ContactRequestFailed(logger, query.UserId, exception.GetType().Name);
            return OperationResult<ContactRequestPage>.Unavailable(ResultCodes.DatabaseUnavailable);
        }
    }

    internal static bool TryParseBox(string? text, out ContactBox box)
    {
        box = default;
        if (string.Equals(text, ContactRequestViewMapper.ReceivedBox, StringComparison.OrdinalIgnoreCase))
        {
            box = ContactBox.Received;
            return true;
        }

        if (string.Equals(text, ContactRequestViewMapper.SentBox, StringComparison.OrdinalIgnoreCase))
        {
            box = ContactBox.Sent;
            return true;
        }

        return false;
    }
}

/// <summary>
/// <c>GET /api/my/contact-requests/{id}</c> (US-2): the author's view (attached cards, the closing time) or the requester's (status only).
/// A request that does not exist and one the caller is not a party of answer the same 404 - staff roles have no way in, because the query
/// itself filters by the caller's id.
/// </summary>
public sealed class GetContactRequestHandler(
    IContactRequestQueries queries,
    TimeProvider time,
    ILogger<GetContactRequestHandler> logger)
{
    public async Task<OperationResult<ContactRequestDetail>> HandleAsync(Guid userId, Guid requestId, CancellationToken cancellationToken)
    {
        try
        {
            if (await queries.IsAccountErasedAsync(userId, cancellationToken))
            {
                return OperationResult<ContactRequestDetail>.Unauthorized(ResultCodes.AccountDeleted);
            }

            var row = await queries.GetDetailAsync(requestId, userId, cancellationToken);
            if (row is null || (row.Request.AuthorId != userId && row.Request.RequesterId != userId))
            {
                return OperationResult<ContactRequestDetail>.NotFound(ResultCodes.ContactRequestNotFound);
            }

            var box = row.Request.AuthorId == userId ? ContactBox.Received : ContactBox.Sent;
            var now = time.GetUtcNow();
            var accepted = ContactRequestViewMapper.Effective(row.Request.Status, row.Request.ExpiresAt, now) == ContactRequestStatus.Accepted;
            var delivery = accepted ? await queries.GetEmailDeliveryAsync([requestId], userId, cancellationToken) : null;
            return OperationResult<ContactRequestDetail>.Ok(ContactRequestViewMapper.Detail(row, box, now, ContactRequestViewMapper.DeliveryOf(delivery, requestId)));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.ContactRequestFailed(logger, userId, exception.GetType().Name);
            return OperationResult<ContactRequestDetail>.Unavailable(ResultCodes.DatabaseUnavailable);
        }
    }
}

/// <summary><c>GET /api/my/contact-requests/summary</c>: how many open requests wait for the caller's answer (the menu badge).</summary>
public sealed class GetContactSummaryHandler(
    IContactRequestQueries queries,
    TimeProvider time,
    ILogger<GetContactSummaryHandler> logger)
{
    public async Task<OperationResult<ContactSummary>> HandleAsync(Guid userId, CancellationToken cancellationToken)
    {
        try
        {
            if (await queries.IsAccountErasedAsync(userId, cancellationToken))
            {
                return OperationResult<ContactSummary>.Unauthorized(ResultCodes.AccountDeleted);
            }

            return OperationResult<ContactSummary>.Ok(new ContactSummary(await queries.CountReceivedOpenAsync(userId, time.GetUtcNow(), cancellationToken)));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.ContactRequestFailed(logger, userId, exception.GetType().Name);
            return OperationResult<ContactSummary>.Unavailable(ResultCodes.DatabaseUnavailable);
        }
    }
}
