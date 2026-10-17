using Microsoft.AspNetCore.Http.Features;

namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// Raises the request body limit from Kestrel's 32 KB to 30 MB for exactly one case: a POST by a <b>signed-in</b> person to a page that
/// accepts photos (ADR-0014). It runs after authentication and authorization and before antiforgery reads the form, so an anonymous
/// request never gets the larger limit (the login redirect answers first), and the form is read with bounded options (the whole
/// upload, a few values). A request that announces more than 30 MB is answered 413 with the generic page before its body is read.
/// </summary>
internal sealed class UploadBodySizeMiddleware(RequestDelegate next)
{
    /// <summary>The largest upload in bytes (five photos of five megabytes and the form fields).</summary>
    public const long MaxBodyBytes = 30L * 1024 * 1024;

    /// <summary>
    /// The largest single multipart section: a photo of 5 MB plus 2 MB of slack (so a photo a little over the limit still gets the
    /// "5 MB or smaller" message). It is a limit per section, not for the whole body, so a huge text field cannot be materialised.
    /// </summary>
    public const long SectionLimitBytes = (5L + 2) * 1024 * 1024;

    /// <summary>The most form values a listing form carries (it has fewer than twenty).</summary>
    public const int MaxFormValues = 64;

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!IsUpload(context))
        {
            await next(context);
            return;
        }

        if (context.Request.ContentLength > MaxBodyBytes)
        {
            await GenericErrorPage.WriteAsync(context, StatusCodes.Status413PayloadTooLarge);
            return;
        }

        var limit = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false })
        {
            limit.MaxRequestBodySize = MaxBodyBytes;
        }

        // The antiforgery check reads the form next: it must find these bounds, not the defaults.
        context.Features.Set<IFormFeature>(new FormFeature(
            context.Request,
            new FormOptions
            {
                MultipartBodyLengthLimit = SectionLimitBytes,
                ValueCountLimit = MaxFormValues,
                BufferBody = false,
            }));

        try
        {
            await next(context);
        }
        catch (InvalidDataException) when (!context.Response.HasStarted)
        {
            // A single multipart section above the per-section limit (SEC-F5A-05): the same answer as a body that is too large.
            await GenericErrorPage.WriteAsync(context, StatusCodes.Status413PayloadTooLarge);
        }
    }

    private static bool IsUpload(HttpContext context) =>
        HttpMethods.IsPost(context.Request.Method)
        && ListingPaths.IsUploadPath(context.Request.Path)
        && context.User.Identity?.IsAuthenticated == true;
}
