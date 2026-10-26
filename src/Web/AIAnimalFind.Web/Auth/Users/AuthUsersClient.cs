using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AIAnimalFind.Web.Main;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Auth.Users;

/// <summary>
/// The typed <see cref="HttpClient"/> for the Admin role API of Auth. Same rules as the Main client (ADR-0014): no retry, no redirects,
/// no cookies, Bearer token of the signed-in Admin, the browser address forwarded by <see cref="ClientIpForwardingHandler"/>, a 64 KB
/// response cap and a <see cref="UsersResult{T}"/> that holds no response text. The token, email, search term and user id are never
/// logged.
/// </summary>
internal sealed class AuthUsersClient(
    HttpClient http,
    IOptions<AuthApiOptions> options,
    ISessionAccessToken tokens,
    ILogger<AuthUsersClient> logger) : IAuthUsersClient
{
    /// <summary>The largest response read (50 users are about 20 KB).</summary>
    internal const long MaxResponseBytes = 64 * 1024;

    internal const string ListOperation = "list-users";
    internal const string GrantOperation = "grant-role";
    internal const string RevokeOperation = "revoke-role";

    internal const int MaxPage = 1_000_000;
    internal const int MaxPageSize = 50;

    private const int MaxTraceIdLength = 64;

    private static readonly string[] _filterRoles = ["User", "Moderator", "Admin"];
    private static readonly string[] _changeableRoles = ["Moderator", "Admin"];
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    /// <summary>Configures the <see cref="HttpClient"/> (DI registration and tests): base address, no overall timeout, the size cap.</summary>
    internal static void Configure(HttpClient client, AuthApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);

        client.BaseAddress = new Uri(options.BaseUrl!, UriKind.Absolute);
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.MaxResponseContentBufferSize = MaxResponseBytes;
    }

    public Task<UsersResult<UserPageWire>> ListAsync(string? emailPrefix, string? role, int page, int pageSize, CancellationToken cancellationToken)
    {
        if (role is not null && !_filterRoles.Contains(role, StringComparer.Ordinal))
        {
            throw new ArgumentException("The role filter must be User, Moderator or Admin.", nameof(role));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(page, MaxPage);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, MaxPageSize);

        var query = new StringBuilder("api/auth/users?");
        if (!string.IsNullOrEmpty(emailPrefix))
        {
            query.Append("email=").Append(Uri.EscapeDataString(emailPrefix)).Append('&');
        }

        if (role is not null)
        {
            query.Append("role=").Append(role).Append('&');
        }

        query.Append(FormattableString.Invariant($"page={page}&pageSize={pageSize}"));
        return SendAsync<UserPageWire>(new HttpRequestMessage(HttpMethod.Get, query.ToString()), ListOperation, cancellationToken);
    }

    public Task<UsersResult<UserRolesWire>> GrantAsync(Guid userId, string role, CancellationToken cancellationToken)
    {
        RequireChangeableRole(role);

        var message = new HttpRequestMessage(HttpMethod.Post, $"api/auth/users/{userId:D}/roles") { Content = JsonContent.Create(new { role }, options: _json) };
        return SendAsync<UserRolesWire>(message, GrantOperation, cancellationToken);
    }

    public Task<UsersResult<UserRolesWire>> RevokeAsync(Guid userId, string role, CancellationToken cancellationToken)
    {
        RequireChangeableRole(role);

        var message = new HttpRequestMessage(HttpMethod.Delete, $"api/auth/users/{userId:D}/roles/{role}");
        return SendAsync<UserRolesWire>(message, RevokeOperation, cancellationToken);
    }

    private static void RequireChangeableRole(string role)
    {
        if (!_changeableRoles.Contains(role, StringComparer.Ordinal))
        {
            throw new ArgumentException("Only Moderator and Admin can be granted or revoked.", nameof(role));
        }
    }

    private async Task<UsersResult<T>> SendAsync<T>(HttpRequestMessage request, string operation, CancellationToken cancellationToken)
        where T : class
    {
        using (request)
        {
            var token = await tokens.GetAsync(cancellationToken);
            if (token is null)
            {
                // Nobody is signed in: there is nothing to send and Auth would answer 401. The caller handles it like any other 401.
                return UsersResult<T>.Failed(new UsersFailure(StatusCodes.Status401Unauthorized, null, null, null, null));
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
                // Not the caller: the per-call timeout elapsed.
                return Unavailable<T>(operation, UsersUnavailableReason.Timeout, null, null, nameof(TimeoutException));
            }
            catch (HttpRequestException exception)
            {
                return Unavailable<T>(operation, UsersUnavailableReason.ConnectionFailed, null, null, exception.GetType().Name);
            }
        }
    }

    private async Task<UsersResult<T>> HandleAsync<T>(HttpResponseMessage response, string operation, CancellationToken cancellationToken)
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
                    return UsersResult<T>.Success(value);
                }
            }
            catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
            {
                return Unavailable<T>(operation, UsersUnavailableReason.InvalidResponse, status, null, exception.GetType().Name);
            }

            return Unavailable<T>(operation, UsersUnavailableReason.InvalidResponse, status, null, null);
        }

        var (code, traceId) = await ReadProblemAsync(response, cancellationToken);
        if (status >= 500)
        {
            return Unavailable<T>(operation, UsersUnavailableReason.ServerError, status, traceId, null);
        }

        if (!IsExpectedFailure(status))
        {
            WebLog.AuthCallFailed(logger, operation, status, "unexpected-status", null, traceId);
        }

        var retryAfter = status == StatusCodes.Status429TooManyRequests ? ReadRetryAfter(response) : null;
        return UsersResult<T>.Failed(new UsersFailure(status, code, retryAfter, traceId, null));
    }

    private static bool IsExpectedFailure(int status) =>
        status is StatusCodes.Status400BadRequest
            or StatusCodes.Status401Unauthorized
            or StatusCodes.Status403Forbidden
            or StatusCodes.Status404NotFound
            or StatusCodes.Status409Conflict
            or StatusCodes.Status429TooManyRequests;

    private UsersResult<T> Unavailable<T>(string operation, UsersUnavailableReason reason, int? status, string? traceId, string? exceptionType)
    {
        WebLog.AuthCallFailed(logger, operation, status, ReasonName(reason), exceptionType, traceId);
        return UsersResult<T>.Failed(UsersFailure.Unavailable(reason, status, traceId));
    }

    private static string ReasonName(UsersUnavailableReason reason) => reason switch
    {
        UsersUnavailableReason.Timeout => "timeout",
        UsersUnavailableReason.ConnectionFailed => "connection-failed",
        UsersUnavailableReason.ServerError => "server-error",
        _ => "invalid-response",
    };

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Retry-After", out var values) ? RetryAfter.Parse(values.FirstOrDefault()) : null;

    /// <summary>Reads only the problem type (reduced to the stable code) and the trace id. Titles, details and errors are never read.</summary>
    private static async Task<(string? Code, string? TraceId)> ReadProblemAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var wire = await response.Content.ReadFromJsonAsync<UsersProblemWire>(_json, cancellationToken);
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
}
