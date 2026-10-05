using Auth.Api.Features.Login;
using Auth.Api.Hosting;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;

namespace Auth.Api.Features.Refresh;

/// <summary>
/// Exchanges a refresh token for a new access token and a new refresh token. Here the refresh token itself is the only
/// credential, so every failure (unknown, empty, malformed, expired, revoked, reused, user gone) is the same static
/// <c>401</c>; the reason is only written to the audit log.
/// </summary>
internal sealed class RefreshHandler(
    IRefreshTokenService refreshTokens,
    IAccessTokenIssuer accessTokens,
    UserManager<AppUser> userManager,
    AuthAudit audit)
{
    public async Task<Results<Ok<TokenResponse>, ProblemHttpResult>> HandleAsync(RefreshRequest? request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var rotation = await refreshTokens.RotateAsync(request?.RefreshToken, cancellationToken);
        if (!rotation.Succeeded || rotation.Token is null)
        {
            if (rotation.Reason == RefreshRejectionReason.ReuseDetected)
            {
                // The service already wrote the reuse warning (1203) for this request; only count the rejection.
                audit.CountRefreshRejection();
            }
            else
            {
                audit.RefreshRejected((rotation.Reason ?? RefreshRejectionReason.NotFound).ToString());
            }

            return Problems.InvalidRefreshToken();
        }

        var user = await userManager.FindByIdAsync(rotation.UserId.ToString("D"));
        if (user is null)
        {
            audit.RefreshRejected("UserNotFound");
            return Problems.InvalidRefreshToken();
        }

        var roles = await userManager.GetRolesAsync(user);
        var access = accessTokens.Issue(user, [.. roles]);

        audit.RefreshSucceeded(user.Id, rotation.Token.SessionId);
        return TypedResults.Ok(TokenResponse.From(access, rotation.Token));
    }
}
