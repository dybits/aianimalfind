using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// Cookie events of the session: where a challenge or a refusal goes. The login redirect carries a validated return URL
/// (BR-8) and, after a session ended, the fixed reason marker; nothing else from the request is ever put into the URL.
/// </summary>
internal sealed class SessionCookieEvents : CookieAuthenticationEvents
{
    private const string LoginPath = "/login";
    private const string AccessDeniedPath = "/access-denied";

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var request = context.Request;
        var target = ReturnUrlPolicy.Resolve($"{request.PathBase}{request.Path}{request.QueryString}");
        var url = $"{LoginPath}?returnUrl={Uri.EscapeDataString(target)}";
        if (context.HttpContext.Items.ContainsKey(SessionCookie.SessionEndedItemKey))
        {
            url += $"&reason={SessionCookie.SessionEndedReason}";
        }

        context.Response.Redirect(url);
        return Task.CompletedTask;
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.Redirect(AccessDeniedPath);
        return Task.CompletedTask;
    }
}
