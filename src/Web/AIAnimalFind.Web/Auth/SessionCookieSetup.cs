using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// Configures the session cookie (design section 7.2): encrypted by Data Protection, <c>__Host-</c> prefix, HttpOnly, Secure,
/// SameSite=Lax, persistent until Auth's absolute session end, and never sliding (BR-9).
/// </summary>
internal sealed class SessionCookieSetup(TimeProvider time) : IConfigureNamedOptions<CookieAuthenticationOptions>
{
    public void Configure(string? name, CookieAuthenticationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (name != SessionCookie.Scheme)
        {
            return;
        }

        options.Cookie.Name = SessionCookie.CookieName;
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.Path = "/";
        options.Cookie.IsEssential = true;
        options.SlidingExpiration = false;
        options.LoginPath = "/login";
        options.AccessDeniedPath = "/access-denied";
        options.ReturnUrlParameter = "returnUrl";
        options.TimeProvider = time;
        options.EventsType = typeof(SessionCookieEvents);
    }

    public void Configure(CookieAuthenticationOptions options) => Configure(SessionCookie.Scheme, options);
}
