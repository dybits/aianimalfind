using System.Security.Claims;
using Auth.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;

namespace Auth.Api.Features.CurrentUser;

/// <summary>
/// Returns the caller's own account. The account is found by the <c>sub</c> claim of the validated access token only:
/// there is no id parameter, so no caller can read another user's account. A token whose subject no longer exists is
/// answered with a bearer challenge (<c>401</c>).
/// </summary>
internal sealed class MeHandler(UserManager<AppUser> userManager)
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
        return TypedResults.Ok(new MeResponse(user.Id, user.Email ?? string.Empty, [.. roles], user.CreatedAt, user.EmailConfirmed));
    }

    private static ChallengeHttpResult Challenge() =>
        TypedResults.Challenge(authenticationSchemes: [JwtBearerDefaults.AuthenticationScheme]);
}
