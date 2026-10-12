using System.Text;
using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// The small fixed page for a request that failed before any page could run (a failed antiforgery check). It contains no
/// technical detail, no exception text, no id and nothing from the request. Plain markup under the strict content security policy.
/// </summary>
internal static class GenericErrorPage
{
    private static readonly byte[] _body = Encoding.UTF8.GetBytes(
        "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\" />" +
        "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />" +
        "<title>Something went wrong</title><link rel=\"stylesheet\" href=\"/css/site.css\" /></head>" +
        "<body><main class=\"page\"><h1>Something went wrong</h1><p>" + UiText.ReloadAndTryAgain + "</p>" +
        "<p><a href=\"/\">Go to the home page</a></p></main></body></html>");

    /// <summary>Writes the page with the given status.</summary>
    public static async Task WriteAsync(HttpContext context, int statusCode)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.ContentLength = _body.Length;
        await context.Response.Body.WriteAsync(_body, context.RequestAborted);
    }
}
