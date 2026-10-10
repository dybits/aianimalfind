using Auth.Api.Hosting;

namespace Auth.Api.Features.Users;

/// <summary>
/// The role management endpoints under <c>/api/auth/users</c>: user lookup, grant and revoke. The whole group is Admin-only (the
/// policy reads the caller's <b>current</b> roles from the database), rate limited per caller, <c>no-store</c> and documented under
/// the tag <c>Users</c>.
/// </summary>
internal static class UsersEndpoints
{
    public const string GroupPrefix = AuthEndpoints.GroupPrefix;
    public const string UsersRoute = "/users";
    public const string Tag = "Users";

    /// <summary>The sentence every role endpoint states about when a change is felt (US-8, BR-11).</summary>
    internal const string TokenWindowText =
        "Role grants take effect at the next refresh or login; a revoke also ends all the user's refresh sessions. " +
        "Access tokens issued earlier stay valid until they expire (at most 15 minutes).";

    public static IEndpointRouteBuilder MapUsers(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Its own group (not a sub-group of the Auth group) so that the tag is Users and not Auth + Users. The routes below it all
        // start with /users, so no route pattern is empty and none ends with a slash.
        var users = endpoints.MapGroup(GroupPrefix)
            .WithTags(Tag)
            .WithProblemTraceId()
            .RequireAuthorization(AuthPolicies.Admin)
            .RequireRateLimiting(RateLimitPolicies.RoleManagement)
            .WithNoStore();

        users.MapListUsers();
        users.MapGrantRole();
        users.MapRevokeRole();

        return endpoints;
    }
}
