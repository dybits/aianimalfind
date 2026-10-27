using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AIAnimalFind.Web.Main;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Auth.Account;

/// <summary>
/// The typed <see cref="HttpClient"/> for the account deletion of Auth. Same rules as the other Auth clients (ADR-0014): no retry, no
/// redirects, no cookies, Bearer token of the signed-in person, the browser address forwarded by <see cref="ClientIpForwardingHandler"/>,
/// a 64 KB response cap and an <see cref="AccountResult{T}"/> that holds no response text. The token, the password and the typed word are
/// never logged. The per-call timeout is <c>AuthApi:Timeout</c> (it must stay at 30 seconds or more: the delete call waits for the role lock
/// and for Main).
/// </summary>
internal sealed class AuthAccountClient(
    HttpClient http,
    IOptions<AuthApiOptions> options,
    ISessionAccessToken tokens,
    ILogger<AuthAccountClient> logger) : IAuthAccountClient
{
    /// <summary>The largest response read (the answers are a few hundred bytes).</summary>
    internal const long MaxResponseBytes = 64 * 1024;

    internal const string InfoOperation = "get-deletion-info";
    internal const string DeleteOperation = "delete-account";
    internal const string Route = "api/auth/me/deletion";

    private const int MaxTraceIdLength = 64;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Configures the <see cref="HttpClient"/> (DI registration and tests): base address, no overall timeout, the size cap.</summary>
    internal static void Configure(HttpClient client, AuthApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);

        client.BaseAddress = new Uri(options.BaseUrl!, UriKind.Absolute);
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.MaxResponseContentBufferSize = MaxResponseBytes;
    }

    public Task<AccountResult<DeletionInfoWire>> GetDeletionInfoAsync(CancellationToken cancellationToken) =>
        SendAsync<DeletionInfoWire>(new HttpRequestMessage(HttpMethod.Get, Route), InfoOperation, cancellationToken);

    public Task<AccountResult<DeleteAccountWire>> DeleteAccountAsync(string? password, string? confirmationWord, CancellationToken cancellationToken)
    {
        // Only the member the account needs is sent; a null member is left out of the JSON.
        var message = new HttpRequestMessage(HttpMethod.Post, Route)
        {
            Content = JsonContent.Create(new DeleteBody(password, confirmationWord), options: _json),
        };
        return SendAsync<DeleteAccountWire>(message, DeleteOperation, cancellationToken);
    }

    private async Task<AccountResult<T>> SendAsync<T>(HttpRequestMessage request, string operation, CancellationToken cancellationToken)
        where T : class
    {
        using (request)
        {
            var token = await tokens.GetAsync(cancellationToken);
            if (token is null)
            {
                // Nobody is signed in: there is nothing to send and Auth would answer 401. The caller handles it like any other 401.
                return AccountResult<T>.Failed(new AccountFailure(StatusCodes.Status401Unauthorized, null, null, null, null));
            }

            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(options.Value.Timeout);

            try
            {
                using var response = await http.SendAsync(request, timeoutSource.Token);
                return await HandleAsync<T>(response, operation, timeoutSource.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Not the caller: the per-call timeout elapsed. A lost answer is safe: a repeated delete gets 410.
                return Unavailable<T>(operation, AccountUnavailableReason.Timeout, null, null, nameof(TimeoutException));
            }
            catch (HttpRequestException exception)
            {
                return Unavailable<T>(operation, AccountUnavailableReason.ConnectionFailed, null, null, exception.GetType().Name);
            }
        }
    }

    private async Task<AccountResult<T>> HandleAsync<T>(HttpResponseMessage response, string operation, CancellationToken cancellationToken)
        where T : class
    {
        var status = (int)response.StatusCode;

        if (response.StatusCode == HttpStatusCode.OK)
        {
            try
            {
                var value = await response.Content.ReadFromJsonAsync<T>(_json, cancellationToken);
                if (value is not null)
                {
                    return AccountResult<T>.Success(value);
                }
            }
            catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
            {
                return Unavailable<T>(operation, AccountUnavailableReason.InvalidResponse, status, null, exception.GetType().Name);
            }

            return Unavailable<T>(operation, AccountUnavailableReason.InvalidResponse, status, null, null);
        }

        var (code, traceId) = await ReadProblemAsync(response, cancellationToken);
        if (status >= 500)
        {
            return Unavailable<T>(operation, AccountUnavailableReason.ServerError, status, traceId, null);
        }

        if (!IsExpectedFailure(status))
        {
            WebLog.AuthCallFailed(logger, operation, status, "unexpected-status", null, traceId);
        }

        var retryAfter = status == StatusCodes.Status429TooManyRequests ? ReadRetryAfter(response) : null;
        return AccountResult<T>.Failed(new AccountFailure(status, code, retryAfter, traceId, null));
    }

    private static bool IsExpectedFailure(int status) =>
        status is StatusCodes.Status400BadRequest
            or StatusCodes.Status401Unauthorized
            or StatusCodes.Status409Conflict
            or StatusCodes.Status410Gone
            or StatusCodes.Status413PayloadTooLarge
            or StatusCodes.Status429TooManyRequests;

    private AccountResult<T> Unavailable<T>(string operation, AccountUnavailableReason reason, int? status, string? traceId, string? exceptionType)
    {
        WebLog.AuthCallFailed(logger, operation, status, ReasonName(reason), exceptionType, traceId);
        return AccountResult<T>.Failed(AccountFailure.Unavailable(reason, status, traceId));
    }

    private static string ReasonName(AccountUnavailableReason reason) => reason switch
    {
        AccountUnavailableReason.Timeout => "timeout",
        AccountUnavailableReason.ConnectionFailed => "connection-failed",
        AccountUnavailableReason.ServerError => "server-error",
        _ => "invalid-response",
    };

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Retry-After", out var values) ? RetryAfter.Parse(values.FirstOrDefault()) : null;

    /// <summary>Reads only the problem type (reduced to the stable code) and the trace id. Titles, details and errors are never read.</summary>
    private static async Task<(string? Code, string? TraceId)> ReadProblemAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var wire = await response.Content.ReadFromJsonAsync<AccountProblemWire>(_json, cancellationToken);
            return wire is null ? (null, null) : (ProblemCodes.CodeOf(wire.Type), SafeTraceId(wire.TraceId));
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
        {
            return (null, null);
        }
    }

    /// <summary>Keeps a trace id only when it is short and made of identifier characters, so it is safe to log.</summary>
    private static string? SafeTraceId(string? value) =>
        !string.IsNullOrEmpty(value) && value.Length <= MaxTraceIdLength && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or ':' or '.')
            ? value
            : null;

    private sealed record DeleteBody(string? Password, string? ConfirmationWord);
}
