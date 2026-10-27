using System.Data.Common;
using System.Security.Claims;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Auth.Api.Features.AccountDeletion;

/// <summary>The caller and the database failure handling that both deletion handlers share.</summary>
internal static class AccountDeletionSupport
{
    /// <summary>The caller's account id: the <c>sub</c> of the validated access token and nothing else. No route, query or body member can name another account.</summary>
    public static bool TryGetCaller(ClaimsPrincipal principal, out Guid userId)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return Guid.TryParse(principal.FindFirstValue("sub"), out userId) && userId != Guid.Empty;
    }

    /// <summary>The bearer challenge (401 with WWW-Authenticate): the token belongs to no account.</summary>
    public static IResult Challenge() => TypedResults.Challenge(authenticationSchemes: [JwtBearerDefaults.AuthenticationScheme]);

    /// <summary>Whether the exception means that the database could not be used (paused or unreachable serverless database, exhausted retries, timeout).</summary>
    public static bool IsDatabaseFailure(Exception exception) =>
        exception is DbException or DbUpdateException or RetryLimitExceededException or TimeoutException;
}
