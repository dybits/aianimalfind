using System.Security.Claims;
using Main.Api.Hosting;
using Main.Application.Listings.Close;
using Main.Application.Listings.Delete;
using Main.Application.Listings.Reopen;
using Main.Domain;
using Main.Domain.Listings;
using Microsoft.AspNetCore.Mvc;

namespace Main.Api.Features.Listings;

/// <summary>The body of <c>POST /api/listings/{id}/close</c>.</summary>
/// <param name="Reason">Why the listing is closed: Reunited, FoundElsewhere, NoLongerSearching or Other.</param>
internal sealed record CloseListingRequest(string? Reason);

/// <summary>
/// <c>POST /api/listings/{id}/close</c>, <c>POST /api/listings/{id}/reopen</c> and <c>DELETE /api/listings/{id}</c>: the author's status
/// changes (US-3). Someone else's, a deleted and an unknown listing all answer 404.
/// </summary>
internal static class ManageListingEndpoints
{
    public const string CloseRoute = "/{id:guid}/close";
    public const string ReopenRoute = "/{id:guid}/reopen";
    public const string DeleteRoute = "/{id:guid}";
    public const string CloseName = "CloseListing";
    public const string ReopenName = "ReopenListing";
    public const string DeleteName = "DeleteListing";

    public static RouteGroupBuilder MapManageListing(this RouteGroupBuilder group)
    {
        group.MapPost(CloseRoute, CloseAsync)
            .WithName(CloseName)
            .WithSummary("Close a listing")
            .WithDescription(
                "Closes the signed-in user's own Active listing with a reason (Reunited, FoundElsewhere, NoLongerSearching or Other). A " +
                "Closed listing leaves the public view and stays visible to its author. A listing that is not Active answers 409 " +
                "listing-not-active.")
            .Produces<ListingDetailsResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Write)
            .WithNoStore();

        group.MapPost(ReopenRoute, ReopenAsync)
            .WithName(ReopenName)
            .WithSummary("Reopen a listing")
            .WithDescription(
                "Makes the signed-in user's own Closed listing Active again. A listing removed by a moderator cannot be reopened " +
                "(409 listing-not-closed); neither can an Active one. The listing counts against the limit of 20 Active listings " +
                "again (409 active-listing-limit).")
            .Produces<ListingDetailsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Write)
            .WithNoStore();

        group.MapDelete(DeleteRoute, DeleteAsync)
            .WithName(DeleteName)
            .WithSummary("Delete a listing")
            .WithDescription(
                "Deletes the signed-in user's own listing. The listing is hidden at once and cannot be restored (no undo). Within 24 hours the listing, its photos, its AI data and its links are deleted for good " +
                "(at most 30 days if a service is down); reports keep only ids and a reason code; moderators' own records of their actions (who acted, when and why) are kept. Deleting a listing that is already deleted, unknown, someone else's (also as a Moderator or Admin) answers 404: " +
                "a repeat is indistinguishable from an unknown id.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Write)
            .WithNoStore();

        return group;
    }

    internal static async Task<IResult> CloseAsync(
        Guid id,
        [FromBody] CloseListingRequest request,
        ClaimsPrincipal principal,
        [FromServices] CloseListingHandler handler,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var reason = ParseReason(request.Reason);
        if (reason is null)
        {
            return MainProblems.Validation(new Dictionary<string, string[]> { ["reason"] = [DomainErrorCodes.ReasonInvalid] });
        }

        var result = await handler.HandleAsync(new CloseListingCommand(user.Id, id, reason.Value), cancellationToken);

        return result.IsSuccess
            ? TypedResults.Ok(ListingResponseMapper.ToResponse(result.Value))
            : MainProblems.FromFailure(result);
    }

    internal static async Task<IResult> ReopenAsync(
        Guid id,
        ClaimsPrincipal principal,
        [FromServices] ReopenListingHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await handler.HandleAsync(new ReopenListingCommand(user.Id, id), cancellationToken);

        return result.IsSuccess
            ? TypedResults.Ok(ListingResponseMapper.ToResponse(result.Value))
            : MainProblems.FromFailure(result);
    }

    internal static async Task<IResult> DeleteAsync(
        Guid id,
        ClaimsPrincipal principal,
        [FromServices] DeleteListingHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await handler.HandleAsync(new DeleteListingCommand(user.Id, id), cancellationToken);

        return result.IsSuccess ? TypedResults.NoContent() : MainProblems.FromFailure(result);
    }

    /// <summary>The names of the enum only (any case): never a number, never a comma list.</summary>
    internal static CloseReason? ParseReason(string? text)
    {
        var trimmed = text?.Trim();
        return !string.IsNullOrEmpty(trimmed) && CreateListingFormReader.TryParseEnum<CloseReason>(trimmed, out var reason) ? reason : null;
    }
}
