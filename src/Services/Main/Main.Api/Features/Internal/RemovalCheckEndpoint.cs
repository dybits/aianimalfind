using Main.Api.Hosting;
using Main.Application.Removal;
using Microsoft.AspNetCore.Mvc;

namespace Main.Api.Features.Internal;

/// <summary>The answer of the removal check.</summary>
/// <param name="Keep"><see langword="true"/> when Main holds anything that protects the account.</param>
/// <param name="Reason"><c>None</c>, <c>Listing</c>, <c>ContactRequest</c> or <c>VerifiedInMain</c>.</param>
internal sealed record RemovalCheckResponse(bool Keep, string Reason);

/// <summary>
/// <c>GET /internal/users/{userId}/removal-check</c> (FEAT-040, ADR-0043): Auth asks, read-only, whether Main holds a listing, a contact
/// request or a verified flag of the user (see <see cref="RemovalCheckHandler"/>). Only a clear <c>keep: false</c> with the reason
/// <c>None</c> lets Auth go on; Auth reads every other answer as "keep".
/// <para>
/// <b>Authorization:</b> the <c>InternalRemovalCheck</c> policy - scheme <c>Internal</c> (an Auth-signed service token with the audience
/// <c>aianimalfind-main-internal</c>, never a user token), <c>sub</c> equal to <c>Jwt:InternalCaller</c> and <c>scope users.removal-check</c>,
/// the token bound to the route user. That scope cannot erase, and the erase scope cannot ask. No rate limit: the token is the gate.
/// </para>
/// <para>
/// <b>Not in OpenAPI / Scalar on purpose (reason for the explicit exclusion):</b> an internal service-to-service route, like the erase
/// route; it is documented here and in ADR-0043. Hosting must block <c>/internal/*</c> at the ingress.
/// </para>
/// </summary>
internal static class RemovalCheckEndpoint
{
    public const string GroupPrefix = "/internal";
    public const string Route = "/users/{userId:guid}/removal-check";
    public const string Name = "CheckUserRemoval";

    public static IEndpointRouteBuilder MapInternalRemovalCheck(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(GroupPrefix).WithProblemTraceId();

        group.MapGet(Route, HandleAsync)
            .WithName(Name)
            .ExcludeFromDescription()
            .RequireAuthorization(MainPolicies.InternalRemovalCheck)
            .WithNoStore();

        return endpoints;
    }

    internal static async Task<IResult> HandleAsync(
        Guid userId,
        [FromServices] RemovalCheckHandler handler,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            return MainProblems.Validation(new Dictionary<string, string[]> { ["userId"] = ["userId.invalid"] });
        }

        var result = await handler.HandleAsync(userId, cancellationToken);

        return result.IsSuccess
            ? TypedResults.Ok(new RemovalCheckResponse(result.Value.Keep, result.Value.Reason.ToString()))
            : MainProblems.FromFailure(result);
    }
}
