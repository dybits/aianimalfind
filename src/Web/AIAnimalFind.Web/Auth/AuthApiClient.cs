using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AIAnimalFind.Web.Hosting.ColdStart;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// The typed <see cref="HttpClient"/> for Auth. It never retries (a repeated refresh would trigger the reuse detection of Auth, a
/// repeated login or registration would be counted twice) with one exception (ADR-0031, FEAT-019): register, login and Google sign-in wait for a cold
/// start within the overall budget of the request, and are sent once more only when the gateway answered "not forwarded" (503 <c>upstream-unavailable</c>
/// or <c>auth-keys-unavailable</c>) or the connection was refused, so nothing reached Auth. It never follows redirects, sends no cookies, and answers with an
/// <see cref="AuthResult{T}"/> that holds no response text.
/// </summary>
internal sealed class AuthApiClient(HttpClient http, IOptions<AuthApiOptions> options, ILogger<AuthApiClient> logger, ColdStartContext? cold = null) : IAuthApiClient
{
    /// <summary>The largest response body read (a token pair is below 2 KB).</summary>
    internal const long MaxResponseBytes = 64 * 1024;

    internal const string RegisterOperation = "register";
    internal const string LoginOperation = "login";
    internal const string GoogleOperation = "google";
    internal const string RefreshOperation = "refresh";
    internal const string MeOperation = "me";
    internal const string LogoutOperation = "logout";
    internal const string ConfirmEmailOperation = "confirm-email";
    internal const string ResendVerificationOperation = "resend-verification";

    /// <summary>The exact 401 detail of Auth when a valid Google proof carries an unverified email (compared ordinal, never rendered).</summary>
    internal const string GoogleEmailNotVerifiedDetail = "Your Google email address is not verified.";

    private const int MaxFieldErrors = 10;
    private const int MaxTraceIdLength = 64;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Configures the <see cref="HttpClient"/> (used by the DI registration and by the unit tests): base address, no
    /// <see cref="HttpClient.Timeout"/> (each call has its own), and the response size cap.
    /// </summary>
    internal static void Configure(HttpClient client, AuthApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);

        client.BaseAddress = new Uri(options.BaseUrl!, UriKind.Absolute);
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.MaxResponseContentBufferSize = MaxResponseBytes;
    }

    public Task<AuthResult<RegisterResult>> RegisterAsync(string email, string password, CancellationToken cancellationToken)
    {
        var wire = new CredentialsWire(email, password);
        var request = Json(HttpMethod.Post, "api/auth/register", wire);
        return SendAsync(request, RegisterOperation, options.Value.Timeout, HttpStatusCode.Created, ReadRegisterAsync, cancellationToken, factory: () => Json(HttpMethod.Post, "api/auth/register", wire));
    }

    public Task<AuthResult<VerificationConfirmed>> ConfirmEmailAsync(string token, CancellationToken cancellationToken)
    {
        // The token travels in the body only: no URL, no query, no header, and the body is never logged.
        var request = Json(HttpMethod.Post, "api/auth/email-verification/confirm", new ConfirmEmailWire(token));
        return SendAsync(request, ConfirmEmailOperation, options.Value.Timeout, HttpStatusCode.OK, ReadConfirmedAsync, cancellationToken);
    }

    public Task<AuthResult<VerificationRequested>> ResendVerificationAsync(string accessToken, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/me/email-verification");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return SendAsync(request, ResendVerificationOperation, options.Value.Timeout, HttpStatusCode.Accepted, ReadRequestedAsync, cancellationToken, HttpStatusCode.OK);
    }

    public Task<AuthResult<AuthTokenPair>> LoginAsync(string email, string password, CancellationToken cancellationToken)
    {
        var wire = new CredentialsWire(email, password);
        var request = Json(HttpMethod.Post, "api/auth/login", wire);
        return SendAsync(request, LoginOperation, options.Value.Timeout, HttpStatusCode.OK, ReadTokensAsync, cancellationToken, factory: () => Json(HttpMethod.Post, "api/auth/login", wire));
    }

    public Task<AuthResult<AuthTokenPair>> GoogleSignInAsync(string idToken, string nonceVerifier, CancellationToken cancellationToken)
    {
        var wire = new GoogleSignInWire(idToken, nonceVerifier);
        var request = Json(HttpMethod.Post, "api/auth/google", wire);
        return SendAsync(request, GoogleOperation, options.Value.Timeout, HttpStatusCode.OK, ReadTokensAsync, cancellationToken, factory: () => Json(HttpMethod.Post, "api/auth/google", wire));
    }

    public Task<AuthResult<AuthTokenPair>> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var request = Json(HttpMethod.Post, "api/auth/refresh", new RefreshTokenWire(refreshToken));

        // No retry factory on purpose: a resent refresh token counts as reuse and Auth revokes the session. This also keeps the call off the
        // request's cold-start deadline, so a refresh that outlives its request (shared via SessionRefreshState) stays safe (FEAT-033).
        return SendAsync(request, RefreshOperation, options.Value.Timeout, HttpStatusCode.OK, ReadTokensAsync, cancellationToken);
    }

    public Task<AuthResult<AuthMe>> MeAsync(string accessToken, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "api/auth/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return SendAsync(request, MeOperation, options.Value.Timeout, HttpStatusCode.OK, ReadMeAsync, cancellationToken);
    }

    public Task<AuthResult<AuthUnit>> LogoutAsync(string accessToken, string refreshToken, CancellationToken cancellationToken)
    {
        var request = Json(HttpMethod.Post, "api/auth/logout", new RefreshTokenWire(refreshToken));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return SendAsync(request, LogoutOperation, options.Value.LogoutTimeout, HttpStatusCode.NoContent, NoBody, cancellationToken);
    }

    private static HttpRequestMessage Json<T>(HttpMethod method, string path, T body) =>
        new(method, path) { Content = JsonContent.Create(body, options: _json) };

    private static Task<AuthUnit> NoBody(HttpResponseMessage response, CancellationToken cancellationToken) =>
        Task.FromResult(new AuthUnit());

    /// <summary>A 201 is a success whatever the body says: an unreadable body only means the mail is not reported as sent.</summary>
    private static async Task<RegisterResult?> ReadRegisterAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var wire = await response.Content.ReadFromJsonAsync<RegisterWire>(_json, cancellationToken);
            return new RegisterResult(string.Equals(wire?.VerificationEmail, "Sent", StringComparison.Ordinal));
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
        {
            return new RegisterResult(false);
        }
    }

    private static async Task<VerificationConfirmed?> ReadConfirmedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var wire = await response.Content.ReadFromJsonAsync<VerificationResultWire>(_json, cancellationToken);
        return wire?.Result switch
        {
            "Verified" => new VerificationConfirmed(false),
            "AlreadyVerified" => new VerificationConfirmed(true),
            _ => null,
        };
    }

    private static async Task<VerificationRequested?> ReadRequestedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var wire = await response.Content.ReadFromJsonAsync<VerificationResultWire>(_json, cancellationToken);
        return wire?.Result switch
        {
            "Sent" => new VerificationRequested(false),
            "AlreadyVerified" => new VerificationRequested(true),
            _ => null,
        };
    }

    private static async Task<AuthTokenPair?> ReadTokensAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var wire = await response.Content.ReadFromJsonAsync<TokenWire>(_json, cancellationToken);
        if (wire is null
            || string.IsNullOrEmpty(wire.AccessToken)
            || string.IsNullOrEmpty(wire.RefreshToken)
            || wire.ExpiresIn <= 0
            || wire.RefreshTokenExpiresIn <= 0)
        {
            return null;
        }

        return new AuthTokenPair(wire.AccessToken, wire.RefreshToken, wire.ExpiresIn, wire.RefreshTokenExpiresIn);
    }

    private static async Task<AuthMe?> ReadMeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var wire = await response.Content.ReadFromJsonAsync<MeWire>(_json, cancellationToken);
        if (wire is null || wire.Id == Guid.Empty || string.IsNullOrWhiteSpace(wire.Email))
        {
            return null;
        }

        var roles = (wire.Roles ?? []).Where(role => !string.IsNullOrWhiteSpace(role)).Select(role => role!).ToList();
        return new AuthMe(wire.Id, wire.Email, roles, wire.EmailVerified, ReadMoment(wire.AccountRemovalDueAt));
    }

    /// <summary>The removal moment: only a JSON string in the round-trip date format counts; anything else is "no moment", never an exception.</summary>
    internal static DateTimeOffset? ReadMoment(System.Text.Json.JsonElement? value) =>
        value is { ValueKind: System.Text.Json.JsonValueKind.String } element
        && DateTimeOffset.TryParse(element.GetString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var moment)
            ? moment.ToUniversalTime()
            : null;

    /// <summary>
    /// Sends one request. With a <paramref name="factory"/> (register, login, Google) and a cold-start context the call waits within the overall budget of
    /// the request and is repeated once when nothing reached Auth; every other call uses its own timeout and is never repeated.
    /// </summary>
    private async Task<AuthResult<T>> SendAsync<T>(
        HttpRequestMessage request,
        string operation,
        TimeSpan timeout,
        HttpStatusCode successStatus,
        Func<HttpResponseMessage, CancellationToken, Task<T?>> readBody,
        CancellationToken cancellationToken,
        HttpStatusCode? alsoSuccessStatus = null,
        Func<HttpRequestMessage>? factory = null)
    {
        if (cold is null || factory is null)
        {
            using (request)
            {
                using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutSource.CancelAfter(timeout);
                return (await AttemptAsync(request, operation, successStatus, readBody, alsoSuccessStatus, timeoutSource.Token, cancellationToken)).Result;
            }
        }

        var current = request;
        for (var attempt = 0; ; attempt++)
        {
            AuthResult<T> result;
            bool refused;
            try
            {
                using var budget = cold.Deadline.CreateToken(cancellationToken);
                (result, refused) = await AttemptAsync(current, operation, successStatus, readBody, alsoSuccessStatus, budget.Token, cancellationToken);
            }
            finally
            {
                current.Dispose();
            }

            if (result.IsSuccess)
            {
                return result;
            }

            var failure = result.Failure;
            var failureClass = TransientFailure.Classify(
                failure.StatusCode,
                failure.ProblemCode,
                failure.Reason == AuthUnavailableReason.Timeout,
                failure.Reason == AuthUnavailableReason.ConnectionFailed);
            var remaining = cold.Deadline.Remaining;
            if (failureClass != FailureClass.Real && attempt == 0 && TransientFailure.IsSafeToRepeat(failureClass, refused) && remaining > TimeSpan.Zero)
            {
                var wait = TimeSpan.FromTicks(Math.Min((failure.RetryAfter ?? cold.Options.RetryDelay).Ticks, Math.Min(TimeSpan.FromSeconds(5).Ticks, remaining.Ticks)));
                ColdStartLog.WriteRepeated(logger, operation, failureClass == FailureClass.NotForwarded ? "not-forwarded" : "connection-refused");
                await Task.Delay(wait, cold.Time, cancellationToken);
                current = factory();
                continue;
            }

            return result;
        }
    }

    private async Task<(AuthResult<T> Result, bool Refused)> AttemptAsync<T>(
        HttpRequestMessage request,
        string operation,
        HttpStatusCode successStatus,
        Func<HttpResponseMessage, CancellationToken, Task<T?>> readBody,
        HttpStatusCode? alsoSuccessStatus,
        CancellationToken bounded,
        CancellationToken cancellationToken)
    {
        var time = cold?.Time ?? TimeProvider.System;
        var started = time.GetTimestamp();

        try
        {
            using var response = await http.SendAsync(request, bounded);
            return (await HandleAsync(response, operation, successStatus, readBody, bounded, alsoSuccessStatus), false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Not the caller: the time limit elapsed.
            return (Unavailable<T>(operation, AuthUnavailableReason.Timeout, null, null, nameof(TimeoutException), null, ElapsedMs(time, started)), false);
        }
        catch (HttpRequestException exception)
        {
            var refused = exception.HttpRequestError == HttpRequestError.ConnectionError;
            return (Unavailable<T>(operation, AuthUnavailableReason.ConnectionFailed, null, null, exception.GetType().Name, null, ElapsedMs(time, started)), refused);
        }
    }

    private static long ElapsedMs(TimeProvider time, long started) => (long)time.GetElapsedTime(started).TotalMilliseconds;

    private async Task<AuthResult<T>> HandleAsync<T>(
        HttpResponseMessage response,
        string operation,
        HttpStatusCode successStatus,
        Func<HttpResponseMessage, CancellationToken, Task<T?>> readBody,
        CancellationToken cancellationToken,
        HttpStatusCode? alsoSuccessStatus = null)
    {
        var status = (int)response.StatusCode;

        if (response.StatusCode == successStatus || (alsoSuccessStatus is { } also && response.StatusCode == also))
        {
            try
            {
                var value = await readBody(response, cancellationToken);
                if (value is not null)
                {
                    return AuthResult<T>.Success(value);
                }
            }
            catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
            {
                return Unavailable<T>(operation, AuthUnavailableReason.InvalidResponse, status, null, exception.GetType().Name);
            }

            return Unavailable<T>(operation, AuthUnavailableReason.InvalidResponse, status, null, null);
        }

        var problem = await ReadProblemAsync(response, cancellationToken);

        // The one 503 the page can explain: Auth's shared send budget is used up or the mail provider failed (FEAT-013). It keeps its code.
        if (status == StatusCodes.Status503ServiceUnavailable && problem.Code == VerificationFailureMapper.EmailUnavailableCode)
        {
            return AuthResult<T>.Failed(new AuthCallFailure(status, AuthCallFailure.NoFieldErrors, ReadRetryAfter(response), problem.TraceId, null, false, problem.Code, null));
        }

        if (status >= 500)
        {
            return Unavailable<T>(operation, AuthUnavailableReason.ServerError, status, problem.TraceId, null, problem.Code);
        }

        var retryAfter = status == StatusCodes.Status429TooManyRequests ? ReadRetryAfter(response) : null;
        var emailNotVerified = operation == GoogleOperation
            && status == StatusCodes.Status401Unauthorized
            && string.Equals(problem.Detail, GoogleEmailNotVerifiedDetail, StringComparison.Ordinal);
        var failure = new AuthCallFailure(status, problem.FieldErrors, retryAfter, problem.TraceId, null, emailNotVerified, problem.Code, problem.RetryAt);

        // A 404 is how Auth says "Google sign-in is switched off": expected for the Google operation only.
        if (!IsExpectedFailure(status) && !(status == StatusCodes.Status404NotFound && operation == GoogleOperation))
        {
            WebLog.AuthCallFailed(logger, operation, status, "unexpected-status", null, problem.TraceId);
        }

        return AuthResult<T>.Failed(failure);
    }

    private static bool IsExpectedFailure(int status) =>
        status is StatusCodes.Status400BadRequest
            or StatusCodes.Status401Unauthorized
            or StatusCodes.Status409Conflict
            or StatusCodes.Status410Gone
            or StatusCodes.Status413PayloadTooLarge
            or StatusCodes.Status415UnsupportedMediaType
            or StatusCodes.Status429TooManyRequests;

    private AuthResult<T> Unavailable<T>(string operation, AuthUnavailableReason reason, int? status, string? traceId, string? exceptionType, string? problemCode = null, long? elapsedMs = null)
    {
        WebLog.AuthCallFailed(logger, operation, status, ReasonName(reason), exceptionType, traceId, elapsedMs);
        return AuthResult<T>.Failed(AuthCallFailure.Unavailable(reason, status, traceId, problemCode));
    }

    private static string ReasonName(AuthUnavailableReason reason) => reason switch
    {
        AuthUnavailableReason.Timeout => "timeout",
        AuthUnavailableReason.ConnectionFailed => "connection-failed",
        AuthUnavailableReason.ServerError => "server-error",
        _ => "invalid-response",
    };

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Retry-After", out var values) ? RetryAfter.Parse(values.FirstOrDefault()) : null;

    /// <summary>
    /// Reads only <c>errors</c>, <c>traceId</c>, <c>detail</c>, the stable code of <c>type</c> and <c>retryAt</c> of a ProblemDetails; any other content, or none, gives nothing.
    /// The detail is only compared (see <see cref="GoogleEmailNotVerifiedDetail"/>), never stored or logged.
    /// </summary>
    private static async Task<(IReadOnlyDictionary<string, string[]> FieldErrors, string? TraceId, string? Detail, string? Code, DateTimeOffset? RetryAt)> ReadProblemAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            var wire = await response.Content.ReadFromJsonAsync<ProblemWire>(_json, cancellationToken);
            if (wire is null)
            {
                return (AuthCallFailure.NoFieldErrors, null, null, null, null);
            }

            var errors = (wire.Errors ?? [])
                .Where(entry => entry.Value is not null)
                .Take(MaxFieldErrors)
                .ToDictionary(entry => entry.Key, entry => entry.Value!, StringComparer.Ordinal);
            return (errors, SafeTraceId(wire.TraceId), wire.Detail, ProblemCodes.CodeOf(wire.Type), wire.RetryAt);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
        {
            return (AuthCallFailure.NoFieldErrors, null, null, null, null);
        }
    }

    /// <summary>Keeps a trace id only when it is short and made of identifier characters, so it is safe to log.</summary>
    private static string? SafeTraceId(string? value) =>
        !string.IsNullOrEmpty(value) && value.Length <= MaxTraceIdLength && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or ':' or '.')
            ? value
            : null;
}
