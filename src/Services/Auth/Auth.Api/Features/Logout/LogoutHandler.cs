using System.Security.Claims;
using Auth.Infrastructure.Tokens;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Auth.Api.Features.Logout;

/// <summary>
/// Revokes the session of a refresh token, but only if that session belongs to the authenticated caller (the user id
/// comes from the access token's <c>sub</c> claim). It always answers <c>204</c> so it reveals nothing about tokens that
/// are unknown, empty or belong to someone else. The access token that was used stays valid until it expires (at most
/// 15 minutes).
/// </summary>
internal sealed class LogoutHandler(IRefreshTokenService refreshTokens)
{
    public async Task<NoContent> HandleAsync(LogoutRequest? request, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        cancellationToken.ThrowIfCancellationRequested();

        if (Guid.TryParse(user.FindFirstValue("sub"), out var userId))
        {
            await refreshTokens.RevokeAsync(request?.RefreshToken, userId, cancellationToken);
        }

        return TypedResults.NoContent();
    }
}
