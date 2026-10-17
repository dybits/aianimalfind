using AIAnimalFind.Web.Auth;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace AIAnimalFind.Web.Main;

/// <summary>
/// <c>GET /listing-photos/{listingId}/{photoId}/{thumb|full}</c>: the same-origin address of a listing photo (ADR-0013, ADR-0014). The
/// browser never talks to Main or to storage; Web asks Main for the photo with the session's token (if any), checks the answer and
/// streams it. Only three headers of Main's answer are used: <c>Content-Type</c> (must be exactly <c>image/jpeg</c>), <c>Content-Length</c>
/// and one of the two <c>Cache-Control</c> values Main sends; the body is capped at 6 MB. UI-internal, not a public API.
/// </summary>
internal static class ListingPhotoProxyEndpoint
{
    public const string Route = "/listing-photos/{listingId:guid}/{photoId:guid}/{size:regex(^(thumb|full)$)}";

    /// <summary>The largest photo body passed on (a full image is a few hundred KB; Main stores at most 2048 px).</summary>
    public const long MaxBodyBytes = 6L * 1024 * 1024;

    internal const string JpegContentType = "image/jpeg";
    /// <summary>How long a started body may stay silent before the copy is given up (a stalled Main must not hold the request).</summary>
    internal static readonly TimeSpan StreamIdleTimeout = TimeSpan.FromSeconds(30);

    internal const string PublicCacheControl = "private, max-age=300";
    internal const string PrivateCacheControl = "private, no-store";

    /// <summary>The same-origin address of a photo.</summary>
    public static string PathOf(Guid listingId, Guid photoId, string size) => $"/listing-photos/{listingId:D}/{photoId:D}/{size}";

    public static IEndpointRouteBuilder MapListingPhotoProxy(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(Route, HandleAsync)
            .WithName("ListingPhoto")
            .AllowAnonymous() // BR-7: the photos of an Active listing are public; the author's other photos go with the session token.
            .ExcludeFromDescription();

        return endpoints;
    }

    internal static Task<IResult> HandleAsync(
        Guid listingId,
        Guid photoId,
        string size,
        HttpContext context,
        [FromServices] IMainApiClient client,
        [FromServices] ILoggerFactory loggerFactory) =>
        HandleCoreAsync(listingId, photoId, size, context, client, loggerFactory, StreamIdleTimeout);

    internal static async Task<IResult> HandleCoreAsync(
        Guid listingId,
        Guid photoId,
        string size,
        HttpContext context,
        IMainApiClient client,
        ILoggerFactory loggerFactory,
        TimeSpan idleTimeout)
    {
        ArgumentNullException.ThrowIfNull(context);

        // An image request answers with the bare status: the status code pages must not turn a 404 into an HTML page.
        var pages = context.Features.Get<IStatusCodePagesFeature>();
        if (pages is not null)
        {
            pages.Enabled = false;
        }

        var result = await client.GetPhotoAsync(listingId, photoId, size, context.RequestAborted);
        var logger = loggerFactory.CreateLogger(typeof(ListingPhotoProxyEndpoint).FullName!);

        if (!result.IsSuccess)
        {
            var status = Refuse(result);
            if (status >= StatusCodes.Status500InternalServerError)
            {
                WebLog.PhotoProxyRefused(logger, result.Unavailable is null ? "unexpected-status" : "no-answer", result.StatusCode);
            }

            result.Dispose();
            return status == StatusCodes.Status429TooManyRequests ? new TooManyResult(result.RetryAfter) : Results.StatusCode(status);
        }

        if (!string.Equals(result.ContentType, JpegContentType, StringComparison.OrdinalIgnoreCase))
        {
            WebLog.PhotoProxyRefused(logger, "content-type", result.StatusCode);
            result.Dispose();
            return Results.StatusCode(StatusCodes.Status502BadGateway);
        }

        if (result.ContentLength > MaxBodyBytes)
        {
            WebLog.PhotoProxyRefused(logger, "too-large", result.StatusCode);
            result.Dispose();
            return Results.StatusCode(StatusCodes.Status502BadGateway);
        }

        // The stored stream and the response behind it are released when the response to the browser ends.
        context.Response.RegisterForDispose(result);

        // The type is set explicitly: only image/jpeg gets this far, and the content headers of Main's answer are not copied (MA-D1).
        context.Response.ContentType = JpegContentType;

        var headers = context.Response.Headers;
        headers.CacheControl = IsPublicCacheControl(result.CacheControl) ? PublicCacheControl : PrivateCacheControl;
        headers.ContentDisposition = "inline";
        headers.XContentTypeOptions = "nosniff";
        if (result.ContentLength is { } length)
        {
            context.Response.ContentLength = length;
        }

        return new CappedStreamResult(result.Content!, MaxBodyBytes, idleTimeout, logger);
    }

    /// <summary>True for exactly Main's cacheable value (<c>private, max-age=300</c>, in whatever order the header was normalised).</summary>
    internal static bool IsPublicCacheControl(string? value) =>
        System.Net.Http.Headers.CacheControlHeaderValue.TryParse(value, out var cc)
        && cc.Private
        && !cc.NoStore
        && !cc.Public
        && cc.MaxAge == TimeSpan.FromSeconds(300);

    /// <summary>The status the browser gets for a refused photo: 404 and 429 pass through; a refused token is a plain 404 (P5); anything else is a bad gateway.</summary>
    internal static int Refuse(MainPhotoResult result) => result.StatusCode switch
    {
        404 or 401 or 403 or 410 => StatusCodes.Status404NotFound,
        429 => StatusCodes.Status429TooManyRequests,
        _ => StatusCodes.Status502BadGateway,
    };

    /// <summary>An empty 429 with the wait Main asked for.</summary>
    private sealed class TooManyResult(TimeSpan? retryAfter) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            if (retryAfter is { } wait)
            {
                httpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(wait.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            return Task.CompletedTask;
        }
    }

    /// <summary>Copies the stored stream and stops - by aborting the connection - if it turns out to be longer than the cap.</summary>
    private sealed class CappedStreamResult(Stream content, long cap, TimeSpan idleTimeout, ILogger logger) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            var buffer = new byte[81_920];
            long copied = 0;
            while (true)
            {
                int read;
                using (var idle = CancellationTokenSource.CreateLinkedTokenSource(httpContext.RequestAborted))
                {
                    idle.CancelAfter(idleTimeout);
                    try
                    {
                        read = await content.ReadAsync(buffer, idle.Token);
                    }
                    catch (OperationCanceledException) when (!httpContext.RequestAborted.IsCancellationRequested)
                    {
                        WebLog.PhotoProxyRefused(logger, "stalled", null);
                        httpContext.Abort();
                        return;
                    }
                }

                if (read == 0)
                {
                    return;
                }

                copied += read;
                if (copied > cap)
                {
                    WebLog.PhotoProxyRefused(logger, "too-large", null);
                    httpContext.Abort();
                    return;
                }

                await httpContext.Response.Body.WriteAsync(buffer.AsMemory(0, read), httpContext.RequestAborted);
            }
        }
    }
}
