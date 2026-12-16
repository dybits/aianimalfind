using System.Security.Claims;
using Main.Api.Hosting;
using Main.Application.Listings.Mine;
using Microsoft.AspNetCore.Mvc;

namespace Main.Api.Features.MyListings;

/// <summary>Maps <c>/api/my/listings</c> (minimal for PR 1: the list of the caller's own listings, US-3/S9).</summary>
internal static class MyListingsEndpoints
{
    public const string GroupPrefix = "/api/my/listings";
    public const string Tag = "My listings";
    public const string Name = "GetMyListings";

    internal const int DefaultPage = 1;
    internal const int DefaultPageSize = 20;

    private const string Description =
        "Returns the signed-in user's own listings in every status (Active, Closed, Removed) except deleted, Active ones first, then Closed and Removed, " +
        "newest first inside each group, with the close reason of a Closed listing. The user is identified by the access token only; there is no way to ask for another user's " +
        "listings. page is 1 to 1000 (default 1), pageSize 1 to 50 (default 20).";

    public static IEndpointRouteBuilder MapMyListings(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(GroupPrefix)
            .WithTags(Tag)
            .WithProblemTraceId();

        group.MapGet(string.Empty, HandleAsync)
            .WithName(Name)
            .WithSummary("List my listings")
            .WithDescription(Description)
            .Produces<MyListingsPageResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .WithNoStore();

        return endpoints;
    }

    internal static async Task<IResult> HandleAsync(
        ClaimsPrincipal principal,
        [FromServices] GetMyListingsHandler handler,
        CancellationToken cancellationToken,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null)
    {
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await handler.HandleAsync(
            new GetMyListingsQuery(user.Id, page ?? DefaultPage, pageSize ?? DefaultPageSize),
            cancellationToken);

        return result.IsSuccess
            ? TypedResults.Ok(MyListingsPageResponse.From(result.Value))
            : MainProblems.FromFailure(result);
    }
}
