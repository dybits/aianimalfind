using Auth.Api.Features.Users;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace Auth.Api.Hosting.Authorization;

/// <summary>
/// Wraps the default authorization result handler. When authorization <b>forbids</b> an authenticated caller on an endpoint of the
/// role management group (the endpoint carries <see cref="RoleManagementAuditMetadata"/>), the denied call is audited (1504) with the
/// actor from the token, the target id from the route and, for a revoke, the role from the route when it is a real role. A challenge
/// (no or invalid token, 401) is never audited here, and nothing is audited for endpoints without the marker. The default handler
/// then runs unchanged, so the response is exactly what it was; a failing audit sink cannot alter it (audit calls never throw).
/// </summary>
internal sealed class AuditingAuthorizationResultHandler(AuthAudit audit) : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(authorizeResult);

        if (authorizeResult.Forbidden && context.GetEndpoint()?.Metadata.GetMetadata<RoleManagementAuditMetadata>() is { } marker)
        {
            audit.RoleManagementDenied(marker.Operation, Subject(context), RouteGuid(context, "userId"), RouteRole(context));
        }

        await _default.HandleAsync(next, context, policy, authorizeResult);
    }

    private static Guid? Subject(HttpContext context) =>
        Guid.TryParse(context.User.FindFirst("sub")?.Value, out var id) ? id : null;

    private static Guid? RouteGuid(HttpContext context, string name) =>
        context.Request.RouteValues.TryGetValue(name, out var value) && Guid.TryParse(value?.ToString(), out var id) ? id : null;

    /// <summary>The role of the route only when it is exactly Moderator or Admin: anything else is caller input and is not logged.</summary>
    private static string? RouteRole(HttpContext context) =>
        context.Request.RouteValues.TryGetValue("role", out var value) && value?.ToString() is { } role && RoleNames.IsGrantable(role) ? role : null;
}
