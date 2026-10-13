using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// <c>POST /account/google</c>, the BFF endpoint behind the Google button (design section 3.2). The page script posts the Google ID
/// token and the nonce verifier of one attempt as JSON; Web forwards them to Auth and, when Auth accepts, sets the session cookie.
/// <para>
/// The endpoint is anonymous because it is a sign-in (the Google proof is the credential). Cross-site requests are refused three
/// ways: the antiforgery header, a same-origin <c>Origin</c> / <c>Sec-Fetch-Site</c> check when the browser sends them, and
/// <c>application/json</c> only. The body is at most 8 KB. Nothing from the body, and nothing from Auth's answer, is logged or echoed.
/// UI-internal, not a public API: it is not in OpenAPI.
/// </para>
/// </summary>
internal static class GoogleSignInEndpoint
{
    public const string Route = "/account/google";

    /// <summary>The largest body accepted (the real body is below 5 KB: a token of at most 4096 characters, a verifier and a path).</summary>
    internal const int MaxBodyBytes = 8 * 1024;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static IEndpointRouteBuilder MapGoogleSignIn(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost(Route, HandleAsync)
            .WithName("GoogleSignIn")
            .AllowAnonymous() // Sign-in: the Google ID token and the nonce verifier are the credential. Antiforgery and origin are checked in the handler.
            .ExcludeFromDescription();

        return endpoints;
    }

    internal static async Task<IResult> HandleAsync(
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] ISignInService signIn)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!IsJson(context.Request) || !IsSameOrigin(context.Request))
        {
            return Json(StatusCodes.Status400BadRequest, GoogleSignInResponse.Error(UiText.ReloadAndTryAgain));
        }

        if (context.User.Identity?.IsAuthenticated == true)
        {
            // Already signed in (for example in another tab): nothing to prove, nothing sent to Auth, no state changed, and only
            // the fixed local path is returned. This comes before the antiforgery check so a stale token cannot show an error.
            return Json(StatusCodes.Status200OK, GoogleSignInResponse.Redirect(ReturnUrlPolicy.DefaultPath));
        }

        try
        {
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            return Json(StatusCodes.Status400BadRequest, GoogleSignInResponse.Error(UiText.ReloadAndTryAgain));
        }

        var body = await ReadBodyAsync(context);
        if (body.TooLarge)
        {
            return Json(StatusCodes.Status413PayloadTooLarge, GoogleSignInResponse.Error(UiText.ReloadAndTryAgain));
        }

        var request = Parse(body.Bytes);
        if (request is null || !request.IsWellFormed)
        {
            return Json(StatusCodes.Status400BadRequest, GoogleSignInResponse.Error(UiText.BadRequest));
        }

        var outcome = await signIn.SignInWithGoogleAsync(context, request.IdToken!, request.NonceVerifier!, request.ReturnUrl, context.RequestAborted);

        return outcome switch
        {
            SignInOutcome.Succeeded succeeded => Json(StatusCodes.Status200OK, GoogleSignInResponse.Redirect(succeeded.RedirectUrl)),
            SignInOutcome.Failed failed => Json(StatusFor(failed.Failure.Kind), GoogleSignInResponse.Error(failed.Failure.Summary ?? UiText.Unavailable, failed.Failure.RetryAfter)),
            _ => Json(StatusCodes.Status502BadGateway, GoogleSignInResponse.Error(UiText.Unavailable)),
        };
    }

    private static int StatusFor(AuthFailureKind kind) => kind switch
    {
        AuthFailureKind.Validation => StatusCodes.Status400BadRequest,
        AuthFailureKind.GoogleRejected or AuthFailureKind.GoogleUnverified or AuthFailureKind.InvalidCredentials => StatusCodes.Status401Unauthorized,
        AuthFailureKind.GoogleDisabled => StatusCodes.Status404NotFound,
        AuthFailureKind.Conflict => StatusCodes.Status409Conflict,
        AuthFailureKind.Throttled => StatusCodes.Status429TooManyRequests,
        AuthFailureKind.GoogleUnavailable => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status502BadGateway,
    };

    private static bool IsJson(HttpRequest request) =>
        MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
        && string.Equals(type.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A browser that sends <c>Sec-Fetch-Site</c> or <c>Origin</c> must say "same origin"; when it sends neither (a non-browser client)
    /// the antiforgery header still has to be valid.
    /// </summary>
    private static bool IsSameOrigin(HttpRequest request)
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
            var chunk = new byte[2048];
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
            // The server's own limit was hit while reading.
            return ([], true);
        }
    }

    private static GoogleSignInRequest? Parse(byte[] body)
    {
        try
        {
            return JsonSerializer.Deserialize<GoogleSignInRequest>(body, _json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonResult Json(int statusCode, GoogleSignInResponse response) => new(statusCode, response);

    /// <summary>A small JSON answer with <c>Cache-Control: no-store</c> (set by the no-store middleware) and no framework formatter.</summary>
    private sealed class JsonResult(int statusCode, GoogleSignInResponse response) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            var bytes = JsonSerializer.SerializeToUtf8Bytes(response, _json);
            httpContext.Response.StatusCode = statusCode;
            httpContext.Response.ContentType = "application/json; charset=utf-8";
            httpContext.Response.ContentLength = bytes.Length;
            await httpContext.Response.Body.WriteAsync(bytes, httpContext.RequestAborted);
        }
    }
}
