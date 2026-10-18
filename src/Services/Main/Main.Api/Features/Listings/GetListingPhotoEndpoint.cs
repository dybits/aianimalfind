using System.Security.Claims;
using Main.Api.Hosting;
using Main.Api.Hosting.Authorization;
using Main.Application.Abstractions;
using Main.Application.Listings.Photos;
using Microsoft.AspNetCore.Mvc;

namespace Main.Api.Features.Listings;

/// <summary><c>GET /api/listings/{id}/photos/{photoId}</c>: streams a stored photo after the visibility check (BR-7, ADR-0013).</summary>
internal static class GetListingPhotoEndpoint
{
    public const string Route = "/{id:guid}/photos/{photoId:guid}";
    public const string Name = "GetListingPhoto";

    internal const string JpegContentType = "image/jpeg";
    internal const string PublicCacheControl = "private, max-age=300";
    internal const string PrivateCacheControl = "private, no-store";
    internal const string ContentSecurityPolicy = "default-src 'none'";

    private const string Description =
        "Streams a photo of a listing as image/jpeg. The photos of an Active listing are public; the photos of a Closed or Removed " +
        "listing are served to its author and to confirmed staff only (with a bearer token), and a deleted or unknown photo answers 404. The query parameter " +
        "size selects the thumbnail (up to 480 px) or the full image (up to 2048 px, the default). Every stored photo is a new JPEG that " +
        "carries no EXIF or GPS data. The response is cacheable by the browser for five minutes for Active listings, and never otherwise.";

    public static RouteGroupBuilder MapGetListingPhoto(this RouteGroupBuilder group)
    {
        group.MapGet(Route, HandleAsync)
            .WithName(Name)
            .WithSummary("Get a photo of a listing")
            .WithDescription(Description)
            .Produces(StatusCodes.Status200OK, contentType: JpegContentType)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .AllowAnonymous() // BR-7: the photos of an Active listing are public; author photos need the bearer token.
            .RequireRateLimiting(RateLimitPolicies.Photos);

        return group;
    }

    internal static async Task<IResult> HandleAsync(
        Guid id,
        Guid photoId,
        ClaimsPrincipal principal,
        HttpContext http,
        [FromServices] GetPhotoHandler handler,
        [FromServices] ICurrentStaffRoleChecker staffRole,
        CancellationToken cancellationToken,
        [FromQuery] string? size = null)
    {
        if (!TryParseSize(size, out var photoSize))
        {
            return MainProblems.Validation(new Dictionary<string, string[]> { ["size"] = ["size.invalid"] });
        }

        // Auth is asked only when the answer matters (a Closed or Removed listing of someone else): Active photos never call it.
        var result = await handler.HandleAsync(
            id,
            photoId,
            photoSize,
            CurrentUser.IdOrNull(principal),
            token => StaffRoles.IsCurrentStaffAsync(principal, staffRole, token),
            cancellationToken);
        if (!result.IsSuccess)
        {
            return MainProblems.FromFailure(result);
        }

        var content = result.Value;

        // The stored stream is released when the response has been written.
        http.Response.RegisterForDisposeAsync(content);

        var headers = http.Response.Headers;
        headers.CacheControl = content.PublicCacheable ? PublicCacheControl : PrivateCacheControl;
        headers.ContentDisposition = "inline";
        headers.ContentSecurityPolicy = ContentSecurityPolicy;
        http.Response.ContentLength = content.Download.Length;

        return TypedResults.Stream(content.Download.Content, JpegContentType);
    }

    /// <summary>The size parameter: absent means full; otherwise exactly <c>thumb</c> or <c>full</c> (any case).</summary>
    internal static bool TryParseSize(string? value, out PhotoSize size)
    {
        size = PhotoSize.Full;
        if (string.IsNullOrEmpty(value))
        {
            return true;
        }

        if (string.Equals(value, "thumb", StringComparison.OrdinalIgnoreCase))
        {
            size = PhotoSize.Thumb;
            return true;
        }

        return string.Equals(value, "full", StringComparison.OrdinalIgnoreCase);
    }
}
