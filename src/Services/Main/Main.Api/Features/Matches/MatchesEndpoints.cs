using System.Security.Claims;
using Main.Api.Hosting;
using Main.Application.Listings.Matches;
using Main.Application.Results;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Main.Api.Features.Matches;

/// <summary>
/// The matches of a listing for its author (FEAT-017): the chip matches, the AI suggestions with the analysis state, and the dismissal of a
/// counterpart. Every route needs a signed-in user and is the owner's alone: another user, a moderator and an administrator get the same 404 as
/// an unknown listing (staff see matches on the moderation routes).
/// </summary>
internal static class MatchesEndpoints
{
    public const string GroupPrefix = "/api/listings";
    public const string Tag = "Matches";
    public const string ChipMatchesName = "GetChipMatches";
    public const string MatchesName = "GetListingMatches";
    public const string DismissName = "DismissMatch";
    public const string UndoName = "UndoMatchDismissal";
    public const string ConfirmName = "ConfirmMatch";

    internal const string ChipMatchesRoute = "/{id:guid}/chip-matches";
    internal const string MatchesRoute = "/{id:guid}/matches";
    internal const string DismissalRoute = "/{id:guid}/matches/{counterpartId:guid}/dismissal";
    internal const string ConfirmationRoute = "/{id:guid}/matches/{counterpartId:guid}/confirmation";

    private const string ChipMatchesDescription =
        "Returns the live chip matches of the signed-in user's own Active listing for the redirect page after a save: other users' Active listings of the opposite " +
        "type that carry the same microchip number (9 or more characters), newest counterpart first, at most five plus the number of further ones. The chip " +
        "number is never part of the response, not even masked; the counterpart is shown with its public fields only. Reading marks the matches as seen. A " +
        "listing that is unknown, deleted or someone else's answers 404 listing-not-found; the author's own Closed or Removed listing answers 409 listing-not-active.";

    private const string MatchesDescription =
        "Returns the matches of the signed-in user's own Active listing: the chip matches first (score 100, reason SameMicrochip, decided live, at most five), the " +
        "analysis state of the AI service and the AI suggestions, best first (each with a score percentage, a distance band, the days apart and reason codes; at most 50). " +
        "The suggestions are grouped in tiers by score: tier 0 holds 30 % and more, then 20 to 29 %, 10 to 19 % and 5 to 9 %; below 5 % nothing is ever returned. " +
        "By default only tier 0 is returned; the optional query parameter tier adds the weaker groups (tier N returns tiers 0 to N). shownTier is the highest tier " +
        "returned, hiddenCount how many suggestions are in weaker tiers, and nextTier the next tier that has one (an empty tier is skipped; absent when nothing is " +
        "hidden). The tier borders are configured in Main (MatchDisplay), so the valid range of tier is 0 to the number of borders minus one (0 to 3 by default). " +
        "The analysisState NotStartedChipMatch means a chip match is live and the AI photo analysis has not been started for it. When the AI result cannot " +
        "be read the state is Unavailable and the chip matches are still returned (this is not an error). A listing without any photo has the state NoPhoto: Main decides it from its own photo count, " +
        "reads no AI result and returns no AI suggestions (chip matches are still returned). Counterparts the author dismissed, and counterparts that are no longer Active, are left out of chipItems and items; " +
        "the dismissed ones that are still Active and would still be a match (a chip match, or an AI suggestion at or above the display floor whatever the tier asked for) are returned in dismissedItems " +
        "so the author can put them back (DELETE the dismissal): the same card shape without a contact member, chip matches first, then best score, at most 50 in total, never counted in hiddenCount, moreChipMatches or the analysis state. " +
        "dismissedItems is always present in this answer (maybe empty); the staff view leaves it out.";

    private const string DismissDescription =
        "Hides one counterpart from the signed-in author's own list (\"Not the same animal\"). It never affects the counterpart's author. Only a counterpart that is " +
        "currently suggested for the listing can be dismissed; anything else, including a counterpart that does not exist, answers the same 404 match-not-found. " +
        "Dismissing twice is a success. A pair the author already confirmed (\"this is my pet\") cannot be dismissed: 409 match-confirmed. Answers 204 without a body.";

    private const string ConfirmDescription =
        "\"This is my pet\" / \"This is the pet I found\": the signed-in author of an Active listing confirms one of its current matches (a live chip match, or a " +
        "suggestion in the listing's result document) and asks the author of the matched listing to exchange e-mail addresses. It is the contact request flow with a " +
        "match wording: one request is sent (the other author has 7 days to answer in \"My contact requests\" and gets one e-mail that says only that someone marked their listing as a match), " +
        "and the confirmation is stored once per pair and side. Needs the consent (consent = true and the current consentVersion, 1) and a verified e-mail address " +
        "(403 email-not-verified, answered before anything else is looked at). Confirming the same pair again while the request is open or accepted answers 200 AlreadyConfirmed " +
        "and writes and sends nothing; after the request ended without acceptance the 24 hour cool-down applies, then a new request is sent and the first confirmation date stays. " +
        "The daily limit of 10 requests is shared with POST /api/contact-requests. A listing that is unknown, deleted or someone else's (also for a Moderator or Admin) answers 404 listing-not-found; " +
        "a counterpart that is not a current match answers 404 match-not-found. 409 codes: listing-not-active (the own listing), match-dismissed (undo the dismissal first), " +
        "listing-not-contactable (the counterpart is closed, deleted or its author is gone), match-request-received (the other person already marked the pair; the requestId member names " +
        "their open request, answer it instead), contact-request-open (you have an open contact request about that listing), contact-already-shared, contact-cooldown (availableAgainAt) and try-again. " +
        "429 contact-daily-limit carries Retry-After and availableAgainAt.";

    private const string UndoDescription =
        "Puts a dismissed counterpart back on the author's list. Idempotent: it answers 204 also when nothing was dismissed. Never sends a signal to the AI service.";

    public static IEndpointRouteBuilder MapMatches(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(GroupPrefix)
            .WithTags(Tag)
            .WithProblemTraceId();

        group.MapGet(ChipMatchesRoute, ChipMatchesAsync)
            .WithName(ChipMatchesName)
            .WithSummary("Chip matches of my listing")
            .WithDescription(ChipMatchesDescription)
            .Produces<ChipMatchesResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .WithNoStore();

        group.MapGet(MatchesRoute, MatchesAsync)
            .WithName(MatchesName)
            .WithSummary("Matches of my listing")
            .WithDescription(MatchesDescription)
            .Produces<ListingMatchesResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .WithNoStore();

        group.MapPost(DismissalRoute, DismissAsync)
            .WithName(DismissName)
            .WithSummary("Dismiss a suggested counterpart")
            .WithDescription(DismissDescription)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Write)
            .WithNoStore();

        group.MapDelete(DismissalRoute, UndoAsync)
            .WithName(UndoName)
            .WithSummary("Undo the dismissal of a counterpart")
            .WithDescription(UndoDescription)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Write)
            .WithNoStore();

        group.MapPost(ConfirmationRoute, ConfirmAsync)
            .WithName(ConfirmName)
            .WithSummary("Confirm a match (\"this is my pet\")")
            .WithDescription(ConfirmDescription)
            .WithMetadata(new UploadBodyLimitMetadata(ContactRequests.ContactRequestsEndpoints.MaxBodyBytes))
            .Produces<MatchConfirmationResponse>(StatusCodes.Status201Created)
            .Produces<MatchConfirmationResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Contact)
            .RequireVerifiedEmail("match-confirm")
            .SyncEmailVerified()
            .WithNoStore();

        return endpoints;
    }

    internal static async Task<IResult> ChipMatchesAsync(
        Guid id,
        ClaimsPrincipal principal,
        [FromServices] GetChipMatchesHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await handler.HandleAsync(user.Id, id, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(ChipMatchesResponse.From(result.Value)) : MainProblems.FromFailure(result);
    }

    internal static async Task<IResult> MatchesAsync(
        Guid id,
        ClaimsPrincipal principal,
        [FromServices] GetListingMatchesHandler handler,
        [FromServices] IOptions<MatchDisplayOptions> display,
        CancellationToken cancellationToken,
        [FromQuery] string? tier = null)
    {
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        // A tier that is not a whole number, or outside 0 .. (borders - 1), is a validation error with a stable code (never the framework's plain 400).
        var tierNumber = 0;
        if (tier is not null
            && (!int.TryParse(tier, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out tierNumber)
                || tierNumber >= display.Value.Borders.Count))
        {
            return MainProblems.Validation(new Dictionary<string, string[]> { ["tier"] = ["tier.invalid"] });
        }

        var result = await handler.HandleAsync(user.Id, id, tierNumber, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(ListingMatchesResponse.From(result.Value)) : MainProblems.FromFailure(result);
    }

    internal static async Task<IResult> DismissAsync(
        Guid id,
        Guid counterpartId,
        ClaimsPrincipal principal,
        [FromServices] DismissMatchHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await handler.HandleAsync(user.Id, id, counterpartId, cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : MainProblems.FromFailure(result);
    }

    internal static async Task<IResult> ConfirmAsync(
        Guid id,
        Guid counterpartId,
        [FromBody] ConfirmMatchBody body,
        ClaimsPrincipal principal,
        [FromServices] ConfirmMatchHandler handler,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);

        // The caller's address snapshot is refreshed from the token (as for a contact request), so a token without an e-mail cannot confirm.
        if (!CurrentUser.TryGet(principal, requireEmail: true, out var user))
        {
            return MainProblems.Unauthorized();
        }

        return ConfirmResult(await handler.HandleAsync(new ConfirmMatchCommand(user.Id, user.Email!, id, counterpartId, body.Consent, body.ConsentVersion), cancellationToken));
    }

    /// <summary>201 with the <c>Location</c> of the new request, 200 for a repeat, or the problem of the failure.</summary>
    internal static IResult ConfirmResult(OperationResult<MatchConfirmationResult> result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (!result.IsSuccess)
        {
            return MainProblems.FromFailure(result);
        }

        var response = MatchConfirmationResponse.From(result.Value);
        return result.Status == ResultStatus.Created
            ? TypedResults.Created($"/api/my/contact-requests/{result.Value.RequestId:D}", response)
            : TypedResults.Ok(response);
    }

    internal static async Task<IResult> UndoAsync(
        Guid id,
        Guid counterpartId,
        ClaimsPrincipal principal,
        [FromServices] UndoDismissalHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await handler.HandleAsync(user.Id, id, counterpartId, cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : MainProblems.FromFailure(result);
    }
}
