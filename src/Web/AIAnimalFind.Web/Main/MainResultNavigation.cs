using AIAnimalFind.Web.Auth;
using Microsoft.AspNetCore.Authentication;

namespace AIAnimalFind.Web.Main;

/// <summary>
/// The two refusals of Main that no page handles itself (ADR-0014): <b>401</b> means the access token was refused, so the session is
/// over - the cookie is deleted and the person goes to the sign-in page with the usual "your session has ended" note and a safe way
/// back; <b>403</b> goes to the access denied page. A short outage of Auth's keys (503 <c>auth-keys-unavailable</c>) is not a 401: the
/// session is kept and the page says "temporarily unavailable" (plan D5). During static rendering a redirect unwinds the page, so a
/// caller returns right after this reports <see langword="true"/>.
/// </summary>
internal sealed class MainResultNavigation(RedirectManager redirect)
{
    /// <summary>The page the person is sent to when the session is over, before the return URL is appended.</summary>
    internal const string LoginPath = "/login";

    internal const string AccessDeniedPath = "/access-denied";

    /// <summary>Handles the failure if it is a session end or a refusal of permission. Returns <see langword="true"/> when it redirected.</summary>
    /// <param name="http">The current request.</param>
    /// <param name="failure">The failure of a Main call.</param>
    /// <param name="returnTo">The in-app page to come back to after signing in (checked by <see cref="ReturnUrlPolicy"/>).</param>
    public Task<bool> TryHandleAsync(HttpContext http, MainFailure failure, string returnTo)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return TryHandleAsync(http, failure.StatusCode, failure.Code, returnTo);
    }

    /// <summary>
    /// The same rule for any service (Main, Auth): 401 is a session end, 403 without a stable code is a missing permission.
    /// </summary>
    /// <param name="http">The current request.</param>
    /// <param name="statusCode">The HTTP status of the failure, or <see langword="null"/> when there was no answer.</param>
    /// <param name="code">The stable problem code, or <see langword="null"/>.</param>
    /// <param name="returnTo">The in-app page to come back to after signing in (checked by <see cref="ReturnUrlPolicy"/>).</param>
    public async Task<bool> TryHandleAsync(HttpContext http, int? statusCode, string? code, string returnTo)
    {
        ArgumentNullException.ThrowIfNull(http);

        if (statusCode == StatusCodes.Status401Unauthorized)
        {
            await http.SignOutAsync(SessionCookie.Scheme);
            redirect.RedirectTo($"{LoginPath}?returnUrl={Uri.EscapeDataString(ReturnUrlPolicy.Resolve(returnTo))}&reason={SessionCookie.SessionEndedReason}");
            return true;
        }

        if (statusCode == StatusCodes.Status403Forbidden && code is null)
        {
            redirect.RedirectTo(AccessDeniedPath);
            return true;
        }

        return false;
    }
}
