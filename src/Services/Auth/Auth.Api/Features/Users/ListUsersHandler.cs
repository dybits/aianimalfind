using System.Security.Claims;
using Auth.Api.Hosting;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Roles;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Auth.Api.Features.Users;

/// <summary>
/// The admin user lookup (US-10). The policy has already established that the caller is a current Admin, so a Moderator or a
/// User never reaches this code and never learns whether a user exists. The email term is normalised like stored emails. The
/// audit entry (1507) carries the Admin, the kind of filter and the number of users returned, never the term or the result.
/// </summary>
internal sealed class ListUsersHandler(IUserDirectory directory, AuthAudit audit)
{
    public async Task<Results<Ok<UserPageResponse>, ProblemHttpResult>> HandleAsync(
        ClaimsPrincipal caller,
        ListUsersRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!Guid.TryParse(caller.FindFirst("sub")?.Value, out var actorId))
        {
            audit.RoleManagementDenied(RoleOperation.Lookup, actorId: null, targetId: null, role: null);
            return Problems.Forbidden();
        }

        var page = request.Page ?? 1;
        var pageSize = request.PageSize ?? ListUsersRequest.DefaultPageSize;
        var prefix = request.Email is null ? null : EmailNormalizer.Normalize(request.Email);

        var found = await directory.SearchAsync(new UserDirectoryQuery(prefix, request.Role, page, pageSize), cancellationToken);

        audit.UserLookup(actorId, FilterKind(prefix is not null, request.Role is not null), found.Items.Count);

        var items = found.Items
            .Select(user => new UserSummaryResponse(
                user.Id,
                user.Email,
                RoleNames.InCanonicalOrder(user.Roles),
                user.EmailProvenByGoogle,
                SignInMethods(user),
                user.CreatedAt))
            .ToList();

        return TypedResults.Ok(new UserPageResponse(items, page, pageSize, found.Total));
    }

    internal static UserLookupFilter FilterKind(bool hasEmail, bool hasRole) => (hasEmail, hasRole) switch
    {
        (true, true) => UserLookupFilter.EmailAndRole,
        (true, false) => UserLookupFilter.Email,
        (false, true) => UserLookupFilter.Role,
        _ => UserLookupFilter.None,
    };

    private static List<string> SignInMethods(UserDirectoryItem user)
    {
        var methods = new List<string>(2);
        if (user.HasPassword)
        {
            methods.Add("password");
        }

        if (user.HasGoogleLogin)
        {
            methods.Add("google");
        }

        return methods;
    }
}
