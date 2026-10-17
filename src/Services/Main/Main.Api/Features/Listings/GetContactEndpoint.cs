using System.Security.Claims;
using Main.Api.Hosting;
using Main.Application.Listings.Contact;
using Microsoft.AspNetCore.Mvc;

namespace Main.Api.Features.Listings;

/// <summary><c>GET /api/listings/{id}/contact</c>: the contact details the author shares, for signed-in users only (US-2, BR-5).</summary>
internal static class GetContactEndpoint
{
    public const string Route = "/{id:guid}/contact";
    public const string Name = "GetListingContact";

    private const string Description =
        "Returns the contact details the author of an Active listing chose to share with signed-in users: the account email and/or a " +
        "phone number. A member is absent when it is not shared, so a listing without shared contact details answers an empty object. " +
        "The listing detail only says which kinds are shared (contactShared); the values are only here. Every signed-in user may read " +
        "30 contact details per hour. A listing that is not Active answers 404 to everyone but its author (the same answer as an " +
        "unknown or deleted listing). Never cached.";

    public static RouteGroupBuilder MapGetContact(this RouteGroupBuilder group)
    {
        group.MapGet(Route, HandleAsync)
            .WithName(Name)
            .WithSummary("Get the shared contact details of a listing")
            .WithDescription(Description)
            .Produces<ContactResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Contact)
            .WithNoStore();

        return group;
    }

    internal static async Task<IResult> HandleAsync(
        Guid id,
        ClaimsPrincipal principal,
        [FromServices] GetContactHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await handler.HandleAsync(id, user.Id, cancellationToken);

        return result.IsSuccess
            ? TypedResults.Ok(new ContactResponse(result.Value.Email, result.Value.Phone))
            : MainProblems.FromFailure(result);
    }
}
