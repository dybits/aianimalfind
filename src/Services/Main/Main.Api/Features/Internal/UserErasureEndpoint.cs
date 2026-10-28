using Main.Api.Hosting;
using Main.Application.Erasure;
using Microsoft.AspNetCore.Mvc;

namespace Main.Api.Features.Internal;

/// <summary>The answer of the erase call. Both counts are for this call only; a repeated call answers zeros.</summary>
/// <param name="ListingsErased">Listings hard-deleted by this call.</param>
/// <param name="PhotoFoldersPending">Photo folders this call could not delete from Blob; Main's retrier finishes them.</param>
/// <param name="ContactRequestsDeleted">Contact requests of the user deleted by this call (additive field, FEAT-011).</param>
internal sealed record EraseUserResponse(int ListingsErased, int PhotoFoldersPending, int ContactRequestsDeleted = 0);

/// <summary>
/// <c>POST /internal/users/{userId}/erasure</c> (FEAT-010, ADR-0021): Auth tells Main that an account was deleted, and Main erases
/// everything it holds about it (see <see cref="EraseUserHandler"/>).
/// <para>
/// <b>Authorization:</b> the <c>InternalErasure</c> policy - scheme <c>Internal</c> (an Auth-signed service token with the audience
/// <c>aianimalfind-main-internal</c>, never a user token), <c>sub</c> equal to <c>Jwt:InternalCaller</c> and <c>scope users.erase</c>.
/// No rate limit: the token is the gate, and Auth calls once per pending row per pass.
/// </para>
/// <para>
/// <b>Not in OpenAPI / Scalar on purpose (reason for the explicit exclusion):</b> it is an internal service-to-service route that is not
/// part of the public API surface and must not be advertised to API consumers. It is documented here, in the README and in
/// ADR-0021. Hosting must block <c>/internal/*</c> at the ingress.
/// </para>
/// </summary>
internal static class UserErasureEndpoint
{
    public const string GroupPrefix = "/internal";
    public const string Route = "/users/{userId:guid}/erasure";
    public const string Name = "EraseUser";

    public static IEndpointRouteBuilder MapInternalErasure(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(GroupPrefix).WithProblemTraceId();

        group.MapPost(Route, HandleAsync)
            .WithName(Name)
            .ExcludeFromDescription()
            .RequireAuthorization(MainPolicies.InternalErasure)
            .WithNoStore();

        return endpoints;
    }

    internal static async Task<IResult> HandleAsync(
        Guid userId,
        [FromServices] EraseUserHandler handler,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            return MainProblems.Validation(new Dictionary<string, string[]> { ["userId"] = ["userId.invalid"] });
        }

        var result = await handler.HandleAsync(userId, cancellationToken);

        return result.IsSuccess
            ? TypedResults.Ok(new EraseUserResponse(result.Value.ListingsErased, result.Value.PhotoFoldersPending, result.Value.ContactRequestsDeleted))
            : MainProblems.FromFailure(result);
    }
}
