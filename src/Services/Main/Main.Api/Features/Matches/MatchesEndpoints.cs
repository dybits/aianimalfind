using System.Security.Claims;
using Main.Api.Hosting;
using Main.Application.Listings.Matches;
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

    internal const string ChipMatchesRoute = "/{id:guid}/chip-matches";
    internal const string MatchesRoute = "/{id:guid}/matches";
    internal const string DismissalRoute = "/{id:guid}/matches/{counterpartId:guid}/dismissal";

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
        "be read the state is Unavailable and the chip matches are still returned (this is not an error). Counterparts the author dismissed, and counterparts that are no longer Active, are left out.";

    private const string DismissDescription =
        "Hides one counterpart from the signed-in author's own list (\"Not the same animal\"). It never affects the counterpart's author. Only a counterpart that is " +
        "currently suggested for the listing can be dismissed; anything else, including a counterpart that does not exist, answers the same 404 match-not-found. " +
        "Dismissing twice is a success. Answers 204 without a body.";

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
