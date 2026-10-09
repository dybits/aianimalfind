using System.Net;
using System.Reflection;
using Auth.Api.Hosting;
using Auth.Infrastructure.Google;
using Microsoft.Extensions.Options;

namespace Auth.Api.Features.DevTools;

/// <summary>
/// The Development-only manual test page for the Google sign-in (<c>GET /dev/google-signin</c> and <c>/dev/google-signin.js</c>,
/// FEAT-003 DQ2). It is the only client of the endpoint until the Blazor app exists: it runs Google Identity Services, builds
/// the nonce, posts <c>{ idToken, nonceVerifier }</c> and shows the answer, so the one real Google sign-in of the manual
/// session can be done. Mapped only in Development and only when Google sign-in is enabled; never listed in the OpenAPI
/// document. The page carries the public client ID in a <c>data-client-id</c> attribute; the script is a separate file
/// (no inline script) and keeps nothing in the browser.
/// </summary>
internal static class DevGoogleSignInPage
{
    public const string PagePath = "/dev/google-signin";
    public const string ScriptPath = "/dev/google-signin.js";
    internal const string HtmlContentType = "text/html; charset=utf-8";
    internal const string ScriptContentType = "text/javascript; charset=utf-8";
    internal const string ClientIdPlaceholder = "{{ClientId}}";

    private static readonly Lazy<string> _html = new(() => ReadResource("google-signin.html"));
    private static readonly Lazy<string> _script = new(() => ReadResource("google-signin.js"));

    /// <summary>True for the two paths of the page; the relaxed security headers apply to these and to nothing else.</summary>
    public static bool IsDevPagePath(PathString path) =>
        path.Equals(PagePath, StringComparison.OrdinalIgnoreCase) || path.Equals(ScriptPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Maps the page when the environment is Development and Google sign-in is enabled; maps nothing otherwise (404).
    /// </summary>
    public static IEndpointRouteBuilder MapDevGoogleSignIn(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        if (!endpoints.ServiceProvider.GetRequiredService<IHostEnvironment>().IsDevelopment() || !AuthEndpoints.IsGoogleEnabled(endpoints))
        {
            return endpoints;
        }

        // AllowAnonymous: a Development-only manual-test harness for an anonymous endpoint. Not in OpenAPI, not in other environments.
        endpoints.MapGet(PagePath, (IOptions<GoogleOptions> options) => Results.Content(RenderPage(options.Value.ClientId), HtmlContentType))
            .AllowAnonymous()
            .ExcludeFromDescription()
            .WithNoStore();

        endpoints.MapGet(ScriptPath, () => Results.Content(_script.Value, ScriptContentType))
            .AllowAnonymous()
            .ExcludeFromDescription()
            .WithNoStore();

        return endpoints;
    }

    /// <summary>The page with the client ID HTML-attribute-encoded (so a malformed value can never break out of the attribute).</summary>
    internal static string RenderPage(string? clientId) =>
        _html.Value.Replace(ClientIdPlaceholder, WebUtility.HtmlEncode(clientId ?? string.Empty), StringComparison.Ordinal);

    internal static string Script => _script.Value;

    internal static string Template => _html.Value;

    private static string ReadResource(string name)
    {
        var assembly = typeof(DevGoogleSignInPage).Assembly;
        using var stream = assembly.GetManifestResourceStream("Auth.Api.DevTools." + name)
            ?? throw new InvalidOperationException($"The embedded resource '{name}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
