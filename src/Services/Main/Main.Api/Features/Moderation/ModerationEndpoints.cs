using System.Security.Claims;
using Main.Api.Hosting;
using Main.Application.Moderation;
using Main.Application.Moderation.MatchFeedback;
using Microsoft.AspNetCore.Mvc;

namespace Main.Api.Features.Moderation;

/// <summary>
/// Maps <c>/api/moderation</c>: the queue of reported listings, the staff view of a listing and the three moderator actions (US-7).
/// Every endpoint needs the <c>Moderator</c> policy: the token names Moderator or Admin <b>and</b> Auth confirms the role now
/// (ADR-0012); a revoked Moderator gets 403 although the token is still valid, and when Auth cannot be asked the answer is 503
/// <c>role-check-unavailable</c> (fail closed). 60 requests per minute per account.
/// </summary>
internal static class ModerationEndpoints
{
    public const string GroupPrefix = "/api/moderation";
    public const string Tag = "Moderation";

    public const string QueueRoute = "/reports";
    public const string StaffListingRoute = "/listings/{id:guid}";
    public const string StaffMatchesRoute = "/listings/{id:guid}/matches";
    public const string RemoveRoute = "/listings/{id:guid}/remove";
    public const string RestoreRoute = "/listings/{id:guid}/restore";
    public const string DismissRoute = "/listings/{id:guid}/dismiss-reports";
    public const string MatchFeedbackRoute = "/match-feedback/weekly";

    public const string QueueName = "GetModerationQueue";
    public const string StaffListingName = "GetStaffListing";
    public const string StaffMatchesName = "GetStaffMatches";
    public const string RemoveName = "RemoveListing";
    public const string RestoreName = "RestoreListing";
    public const string DismissName = "DismissListingReports";
    public const string MatchFeedbackName = "GetMatchFeedbackWeekly";

    internal const int DefaultPage = 1;
    internal const int DefaultPageSize = 20;

    public static IEndpointRouteBuilder MapModeration(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(GroupPrefix)
            .WithTags(Tag)
            .WithProblemTraceId();

        group.MapGet(QueueRoute, QueueAsync)
            .WithName(QueueName)
            .WithSummary("List reported listings")
            .WithDescription(
                "Returns the listings with unresolved reports for a Moderator or Admin: the most reported first, then the one with the oldest " +
                "unresolved report, with the reasons and their counts. page is 1 to 1000 (default 1), pageSize 1 to 50 (default 20). The " +
                "role is checked against Auth on every call: a revoked Moderator gets 403 although the token is still valid, and 503 " +
                "role-check-unavailable means Auth could not be asked.")
            .Produces<ModerationQueueResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Moderator)
            .RequireRateLimiting(RateLimitPolicies.Moderation)
            .WithNoStore();

        group.MapGet(StaffListingRoute, StaffListingAsync)
            .WithName(StaffListingName)
            .WithSummary("Get a listing as staff")
            .WithDescription(
                "Returns any listing that is not deleted, in any status including Removed, for a Moderator or Admin: the listing with its " +
                "exact location, chip number, removal reason and the author's account email, every report with its reporter and the audit " +
                "trail. Unknown and deleted listings answer 404. The role is checked against Auth on every call.")
            .Produces<StaffListingResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Moderator)
            .RequireRateLimiting(RateLimitPolicies.Moderation)
            .WithNoStore();

        group.MapGet(StaffMatchesRoute, StaffMatchesAsync)
            .WithName(StaffMatchesName)
            .WithSummary("Get the matches of a listing as staff")
            .WithDescription(
                "Returns the matches of any listing that is not deleted, in any status, for a Moderator or Admin: the chip matches (score 100, " +
                "reason SameMicrochip) and every AI suggestion of 5 % or more at once, best first (no tiers, at most 50: shownTier is the last tier, hiddenCount 0), with the analysis state, in the same shape as the author's view but without the " +
                "author's dismissals and without marking anything as seen. A listing without any photo has the analysis state NoPhoto and no AI suggestions (chip matches are still returned). The chip number is never part of the response. Unknown and deleted " +
                "listings answer 404 listing-not-found. The role is checked against Auth on every call.")
            .Produces<Main.Api.Features.Matches.ListingMatchesResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Moderator)
            .RequireRateLimiting(RateLimitPolicies.Moderation)
            .WithNoStore();

        group.MapPost(RemoveRoute, RemoveAsync)
            .WithName(RemoveName)
            .WithSummary("Remove a listing")
            .WithDescription(
                "Removes an Active or Closed listing with a reason of 1 to 500 characters. The listing leaves every public view and search; its " +
                "author still sees it with the reason and cannot edit or reopen it. The open reports are resolved as Removed and one audit " +
                "entry is written. A listing nobody reported can be removed too. A listing that is already Removed answers 409 " +
                "listing-not-removable; two moderators acting at once: one gets 409 listing-modified.")
            .Produces<StaffListingResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Moderator)
            .RequireRateLimiting(RateLimitPolicies.Moderation)
            .WithNoStore();

        group.MapPost(RestoreRoute, RestoreAsync)
            .WithName(RestoreName)
            .WithSummary("Restore a removed listing")
            .WithDescription(
                "Returns a Removed listing to the status it had before the removal, with a reason of 1 to 500 characters. A listing that was " +
                "Closed stays Closed; one that was Active comes back Active, unless its author already has 20 Active listings or the earlier " +
                "status is unknown (removed before it was recorded): then it comes back Closed and the response carries actionNotice " +
                "restored-as-closed-active-limit when the cap was the reason. The author can reopen it later. The check runs under the author's " +
                "quota lock. Its open reports are resolved as Restored and one audit entry (with resultingStatus and activeLimitApplied) is " +
                "written. A listing that is not Removed answers 409 listing-not-removed; a quota lock timeout answers 409 try-again.")
            .Produces<StaffListingResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Moderator)
            .RequireRateLimiting(RateLimitPolicies.Moderation)
            .WithNoStore();

        group.MapPost(DismissRoute, DismissAsync)
            .WithName(DismissName)
            .WithSummary("Dismiss the reports of a listing")
            .WithDescription(
                "Resolves the open reports of a listing as Dismissed with a reason of 1 to 500 characters; the listing stays as it is and " +
                "leaves the queue. One audit entry is written. A listing without open reports answers 409 no-open-reports.")
            .Produces<StaffListingResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Moderator)
            .RequireRateLimiting(RateLimitPolicies.Moderation)
            .WithNoStore();

        group.MapGet(MatchFeedbackRoute, MatchFeedbackAsync)
            .WithName(MatchFeedbackName)
            .WithSummary("Get weekly match feedback counts")
            .WithDescription(
                "Returns, for a Moderator or Admin, how many matches users confirmed (\"this is my pet\") and rejected (\"not my pet\") in each of " +
                "the last 12 ISO weeks (Monday 00:00 UTC to the next Monday 00:00 UTC), newest first, always exactly 12 weeks with zeros for " +
                "weeks without feedback. The current week is partial. A confirmation counts once per side, so both owners confirming a pair is 2; " +
                "a rejection counts when it was given and stays counted only while it stands: an undone rejection, an erased account and a deleted " +
                "listing drop out on the next read. Only counts are returned, no identifiers. The role is checked against Auth on every call: a " +
                "revoked Moderator gets 403 although the token is still valid, and 503 role-check-unavailable means Auth could not be asked; " +
                "503 database-unavailable means the database could not be reached.")
            .Produces<MatchFeedbackWeeklyResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Moderator)
            .RequireRateLimiting(RateLimitPolicies.Moderation)
            .WithNoStore();

        return endpoints;
    }

    internal static async Task<IResult> QueueAsync(
        [FromServices] GetModerationQueueHandler handler,
        CancellationToken cancellationToken,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null)
    {
        var result = await handler.HandleAsync(new GetModerationQueueQuery(page ?? DefaultPage, pageSize ?? DefaultPageSize), cancellationToken);

        return result.IsSuccess ? TypedResults.Ok(ModerationQueueResponse.From(result.Value)) : MainProblems.FromFailure(result);
    }

    internal static async Task<IResult> MatchFeedbackAsync(
        [FromServices] GetMatchFeedbackWeeklyHandler handler,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(MatchFeedbackWeeklyResponse.From(await handler.HandleAsync(cancellationToken)));

    internal static async Task<IResult> StaffListingAsync(
        Guid id,
        [FromServices] GetStaffListingHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(id, cancellationToken);

        return result.IsSuccess ? TypedResults.Ok(StaffListingResponse.From(result.Value)) : MainProblems.FromFailure(result);
    }

    internal static async Task<IResult> StaffMatchesAsync(
        Guid id,
        [FromServices] Main.Application.Listings.Matches.GetStaffMatchesHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(id, cancellationToken);

        return result.IsSuccess ? TypedResults.Ok(Main.Api.Features.Matches.ListingMatchesResponse.From(result.Value)) : MainProblems.FromFailure(result);
    }

    internal static Task<IResult> RemoveAsync(
        Guid id,
        [FromBody] ModerationReasonRequest request,
        ClaimsPrincipal principal,
        [FromServices] RemoveListingHandler handler,
        CancellationToken cancellationToken) =>
        ActAsync(id, request, principal, handler.HandleAsync, cancellationToken);

    internal static Task<IResult> RestoreAsync(
        Guid id,
        [FromBody] ModerationReasonRequest request,
        ClaimsPrincipal principal,
        [FromServices] RestoreListingHandler handler,
        CancellationToken cancellationToken) =>
        ActAsync(id, request, principal, handler.HandleAsync, cancellationToken);

    internal static Task<IResult> DismissAsync(
        Guid id,
        [FromBody] ModerationReasonRequest request,
        ClaimsPrincipal principal,
        [FromServices] DismissReportsHandler handler,
        CancellationToken cancellationToken) =>
        ActAsync(id, request, principal, handler.HandleAsync, cancellationToken);

    private static async Task<IResult> ActAsync(
        Guid id,
        ModerationReasonRequest request,
        ClaimsPrincipal principal,
        Func<ModerationCommand, CancellationToken, Task<Main.Application.Results.OperationResult<StaffListingView>>> action,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The audit entry keeps a snapshot of the moderator's email, so the token must carry one.
        if (!CurrentUser.TryGet(principal, requireEmail: true, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await action(new ModerationCommand(user.Id, user.Email!, id, request.Reason), cancellationToken);

        return result.IsSuccess ? TypedResults.Ok(StaffListingResponse.From(result.Value)) : MainProblems.FromFailure(result);
    }
}
