using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AIAnimalFind.Web.Auth;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace AIAnimalFind.Web.Places;

/// <summary>
/// <c>POST /places/search</c>, the BFF endpoint behind the address search of the location picker (ADR-0019, design section 3.2). The page
/// script posts <c>{ "query": "..." }</c> as JSON; Web answers with up to five places. UI-internal, not a public API: it is not in OpenAPI.
/// <para>
/// The endpoint requires a signed-in session: its only callers are the publish and edit forms (SEC-F8A-01). An anonymous call gets a
/// plain 401 from the cookie scheme before the handler runs, so it never reaches the gate, the cache or Nominatim. It is read-only and
/// changes no state, so there is no antiforgery token. A cross-site request is refused by <c>application/json</c> only (a cross-site
/// browser request needs a preflight that Web never grants, there is no CORS) and by a same-origin <c>Sec-Fetch-Site</c> / <c>Origin</c>
/// check. The body is at most 1 KB. The query is personal data: it is never logged, echoed or put in a URL, and no answer carries
/// the geocoder's own text of an error.
/// </para>
/// </summary>
internal static class PlaceSearchEndpoint
{
    public const string Route = "/places/search";

    /// <summary>The largest body accepted: the longest query is 100 characters.</summary>
    internal const int MaxBodyBytes = 1024;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static IEndpointRouteBuilder MapPlaceSearch(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost(Route, HandleAsync)
            .WithName("PlaceSearch")
            .RequireAuthorization() // Signed-in people only (publish and edit are sign-in only; no anonymous consumer yet, SEC-F8A-01); JSON-only and same-origin checks are in the handler.
            .ExcludeFromDescription();

        return endpoints;
    }

    internal static async Task<IResult> HandleAsync(HttpContext context, [FromServices] IPlaceSearchService search)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(search);

        if (context.User.Identity?.IsAuthenticated != true)
        {
            // Defence in depth: the authorization middleware already answers 401 before this point.
            return Json(StatusCodes.Status401Unauthorized, PlaceSearchResponse.Error(UiText.PlaceSearchSignIn));
        }

        if (!search.Enabled)
        {
            return Json(StatusCodes.Status404NotFound, PlaceSearchResponse.Error(UiText.PlaceSearchUnavailable));
        }

        if (!IsJson(context.Request))
        {
            return Json(StatusCodes.Status415UnsupportedMediaType, PlaceSearchResponse.Error(UiText.BadRequest));
        }

        if (!IsSameOrigin(context.Request))
        {
            return Json(StatusCodes.Status400BadRequest, PlaceSearchResponse.Error(UiText.ReloadAndTryAgain));
        }

        var body = await ReadBodyAsync(context);
        if (body.TooLarge)
        {
            return Json(StatusCodes.Status413PayloadTooLarge, PlaceSearchResponse.Error(UiText.BadRequest));
        }

        var request = Parse(body.Bytes);
        if (request is null)
        {
            return Json(StatusCodes.Status400BadRequest, PlaceSearchResponse.Error(UiText.BadRequest));
        }

        var result = await search.SearchAsync(request.Query, PlaceCaller.KeyOf(context), context.RequestAborted);

        switch (result.Status)
        {
            case PlaceSearchStatus.Found:
                return Json(
                    StatusCodes.Status200OK,
                    new PlaceSearchResponse(
                        [.. result.Items.Select(item => new PlaceItem(item.Label, item.ShortName, item.Latitude, item.Longitude))],
                        UiText.PlaceSearchAttribution,
                        null,
                        null));

            case PlaceSearchStatus.Invalid:
                return Json(StatusCodes.Status400BadRequest, PlaceSearchResponse.Error(UiText.PlaceQueryProblem(result.Problem)));

            case PlaceSearchStatus.RateLimited:
                var seconds = (int)Math.Ceiling(result.RetryAfter.TotalSeconds);
                context.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                return Json(StatusCodes.Status429TooManyRequests, PlaceSearchResponse.Error(UiText.PlaceSearchThrottled, seconds));

            case PlaceSearchStatus.Disabled:
                return Json(StatusCodes.Status404NotFound, PlaceSearchResponse.Error(UiText.PlaceSearchUnavailable));

            default:
                return Json(StatusCodes.Status503ServiceUnavailable, PlaceSearchResponse.Error(UiText.PlaceSearchUnavailable));
        }
    }

    private static bool IsJson(HttpRequest request) =>
        MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
        && string.Equals(type.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A browser that sends <c>Sec-Fetch-Site</c> or <c>Origin</c> must say "same origin" (the origin <c>null</c> of a sandboxed frame
    /// is not the site); a client that sends neither is not a browser tab of another site, and the answer holds nothing private.
    /// </summary>
    internal static bool IsSameOrigin(HttpRequest request)
    {
        if (request.Headers.TryGetValue("Sec-Fetch-Site", out var site)
            && !string.Equals(site.ToString(), "same-origin", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (request.Headers.TryGetValue(HeaderNames.Origin, out var origin))
        {
            return string.Equals(origin.ToString(), $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private static async Task<(byte[] Bytes, bool TooLarge)> ReadBodyAsync(HttpContext context)
    {
        var request = context.Request;
        if (request.ContentLength > MaxBodyBytes)
        {
            return ([], true);
        }

        var limit = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false })
        {
            limit.MaxRequestBodySize = MaxBodyBytes;
        }

        try
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[512];
            int read;
            while ((read = await request.Body.ReadAsync(chunk, context.RequestAborted)) > 0)
            {
                if (buffer.Length + read > MaxBodyBytes)
                {
                    return ([], true);
                }

                buffer.Write(chunk, 0, read);
            }

            return (buffer.ToArray(), false);
        }
        catch (BadHttpRequestException)
        {
            return ([], true);
        }
    }

    private static PlaceSearchRequest? Parse(byte[] body)
    {
        try
        {
            var request = JsonSerializer.Deserialize<PlaceSearchRequest>(body, _json);
            return request?.Query is null ? null : request;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonResult Json(int statusCode, PlaceSearchResponse response) => new(statusCode, response);

    /// <summary>A small JSON answer with <c>Cache-Control: no-store</c> and no framework formatter.</summary>
    private sealed class JsonResult(int statusCode, PlaceSearchResponse response) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            var bytes = JsonSerializer.SerializeToUtf8Bytes(response, _json);
            httpContext.Response.StatusCode = statusCode;
            httpContext.Response.Headers.CacheControl = "no-store";
            httpContext.Response.ContentType = "application/json; charset=utf-8";
            httpContext.Response.ContentLength = bytes.Length;
            await httpContext.Response.Body.WriteAsync(bytes, httpContext.RequestAborted);
        }
    }
}

/// <summary>The body of <c>POST /places/search</c>.</summary>
/// <param name="Query">The address or place the person typed.</param>
internal sealed record PlaceSearchRequest(string? Query);

/// <summary>One suggestion in the answer.</summary>
/// <param name="Label">The full description.</param>
/// <param name="ShortName">A short name for the "Area name" field, or empty.</param>
/// <param name="Latitude">Degrees north, 5 decimals.</param>
/// <param name="Longitude">Degrees east, 5 decimals.</param>
internal sealed record PlaceItem(string Label, string ShortName, double Latitude, double Longitude);

/// <summary>
/// What <c>/places/search</c> answers: <see cref="Items"/> and the <see cref="Attribution"/> line on success, otherwise a fixed
/// <see cref="Message"/> from <see cref="UiText"/> and, for a rate limit, the wait in seconds. It never holds the geocoder's wording.
/// </summary>
internal sealed record PlaceSearchResponse(IReadOnlyList<PlaceItem>? Items, string? Attribution, string? Message, int? RetryAfterSeconds)
{
    public static PlaceSearchResponse Error(string message, int? retryAfterSeconds = null) => new(null, null, message, retryAfterSeconds);
}
