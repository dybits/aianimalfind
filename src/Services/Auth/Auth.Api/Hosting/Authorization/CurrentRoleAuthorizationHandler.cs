using Auth.Infrastructure.Roles;
using Microsoft.AspNetCore.Authorization;

namespace Auth.Api.Hosting.Authorization;

/// <summary>
/// Evaluates <see cref="CurrentRoleRequirement"/> against the roles the caller holds in the database. The caller is found by
/// the <c>sub</c> claim of the validated access token; a missing or unparsable subject, an unknown account or an account
/// without the role fails the requirement (nothing succeeds by default). The roles are read once per request: the result is
/// cached in <see cref="HttpContext.Items"/>, so several endpoint filters or policies cost one query.
/// </summary>
internal sealed class CurrentRoleAuthorizationHandler(ICurrentRoleReader roles, IHttpContextAccessor httpContextAccessor)
    : AuthorizationHandler<CurrentRoleRequirement>
{
    internal const string CacheKeyPrefix = "Auth.CurrentRoles:";

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, CurrentRoleRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (!Guid.TryParse(context.User.FindFirst("sub")?.Value, out var userId) || userId == Guid.Empty)
        {
            return;
        }

        var httpContext = context.Resource as HttpContext ?? httpContextAccessor.HttpContext;
        var current = await ReadAsync(userId, httpContext);

        if (current.Any(requirement.Accepts))
        {
            context.Succeed(requirement);
        }
    }

    private async Task<IReadOnlyList<string>> ReadAsync(Guid userId, HttpContext? httpContext)
    {
        var key = CacheKeyPrefix + userId.ToString("N");
        if (httpContext is not null && httpContext.Items.TryGetValue(key, out var cached) && cached is IReadOnlyList<string> known)
        {
            return known;
        }

        var read = await roles.GetRolesAsync(userId, httpContext?.RequestAborted ?? CancellationToken.None);
        if (httpContext is not null)
        {
            httpContext.Items[key] = read;
        }

        return read;
    }
}
