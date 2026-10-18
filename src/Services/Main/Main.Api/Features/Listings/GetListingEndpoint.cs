using System.Security.Claims;
using Main.Api.Hosting;
using Main.Api.Hosting.Authorization;
using Main.Application.Abstractions;
using Main.Application.Listings.Details;
using Microsoft.AspNetCore.Mvc;

namespace Main.Api.Features.Listings;

/// <summary><c>GET /api/listings/{id}</c>: the detail of a listing for whoever asks (US-5).</summary>
internal static class GetListingEndpoint
{
    public const string Route = "/{id:guid}";
    public const string Name = "GetListing";

    private const string Description =
        "Returns one listing. Anyone may read an Active listing, with the area text and an approximate location (a point rounded to " +
        "about 300 m); the exact location, the chip number and the contact details are never part of the public shape. The author sees " +
        "their own listing in any status except deleted, with the exact location, the chip number, the close or removal reason and the " +
        "row version. An optional bearer token is only used to recognise the author and staff: a Moderator or Admin (confirmed by Auth for this request) gets the staff shape with the exact location, the chip number, the removal reason and the author's email, in any status except deleted. A Closed listing opened by anyone else answers 410 " +
        "without any detail; an unknown, deleted or Removed listing answers one and the same 404, so the answer never says why.";

    public static RouteGroupBuilder MapGetListing(this RouteGroupBuilder group)
    {
        group.MapGet(Route, HandleAsync)
            .WithName(Name)
            .WithSummary("Get a listing")
            .WithDescription(Description)
            .Produces<ListingDetailsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status410Gone)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .AllowAnonymous() // BR-1: anyone may read an Active listing; the shape depends on the optional bearer token.
            .RequireRateLimiting(RateLimitPolicies.Read)
            .WithNoStore();

        return group;
    }

    internal static async Task<IResult> HandleAsync(
        Guid id,
        ClaimsPrincipal principal,
        [FromServices] GetListingHandler handler,
        [FromServices] ICurrentStaffRoleChecker staffRole,
        CancellationToken cancellationToken)
    {
        // Auth is asked only when the token names a staff role (a visitor or a plain user never costs a call), and an outage of Auth
        // means "not staff": this endpoint never answers 503 for it (plan P2).
        var isStaff = await StaffRoles.IsCurrentStaffAsync(principal, staffRole, cancellationToken);
        var result = await handler.HandleAsync(id, CurrentUser.IdOrNull(principal), isStaff, cancellationToken);

        return result.IsSuccess
            ? TypedResults.Ok(ListingResponseMapper.ToResponse(result.Value))
            : MainProblems.FromFailure(result);
    }
}
