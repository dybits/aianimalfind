using System.Security.Claims;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.UnverifiedRemoval;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Auth.Api.Features.CurrentUser;

/// <summary>
/// Returns the caller's own account. The account is found by the <c>sub</c> claim of the validated access token only:
/// there is no id parameter, so no caller can read another user's account. A token whose subject no longer exists is
/// answered with a bearer challenge (<c>401</c>).
/// </summary>
internal sealed class MeHandler(UserManager<AppUser> userManager, IOptions<UnverifiedRemovalOptions> removal)
{
    public async Task<Results<Ok<MeResponse>, ChallengeHttpResult>> HandleAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        cancellationToken.ThrowIfCancellationRequested();

        if (!Guid.TryParse(principal.FindFirstValue("sub"), out var userId))
        {
            return Challenge();
        }

        var user = await userManager.FindByIdAsync(userId.ToString("D"));
        if (user is null)
        {
            return Challenge();
        }

        var roles = await userManager.GetRolesAsync(user);
        return TypedResults.Ok(new MeResponse(user.Id, user.Email ?? string.Empty, [.. roles], user.CreatedAt, user.EmailConfirmed, await RemovalDueAtAsync(user, roles)));
    }

    /// <summary>
    /// FEAT-040: the stored moment, only when the account is under the rule (the same rule the worker uses) and the removal is not switched off.
    /// Never another person's moment: the user is the caller's own row.
    /// </summary>
    private async Task<DateTimeOffset?> RemovalDueAtAsync(AppUser user, IList<string> roles)
    {
        if (removal.Value.Mode == UnverifiedRemovalMode.Off || user.RemovalDueAt is null || user.EmailConfirmed)
        {
            return null;
        }

        var logins = await userManager.GetLoginsAsync(user);
        return UnverifiedRemovalRule.IsCandidate(user, logins.Count, roles) ? user.RemovalDueAt : null;
    }

    private static ChallengeHttpResult Challenge() =>
        TypedResults.Challenge(authenticationSchemes: [JwtBearerDefaults.AuthenticationScheme]);
}
