using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Main.Infrastructure.Auth;

/// <summary>How a call to Auth <c>GET /api/auth/me</c> ended.</summary>
public enum AuthMeOutcome
{
    /// <summary>Auth answered 200: <see cref="AuthMeResult.Roles"/> holds the current roles.</summary>
    Roles,

    /// <summary>Auth does not accept the token (401, 403): the caller has no valid account any more.</summary>
    Unauthorized,

    /// <summary>Auth gave no usable answer (timeout, no connection, 5xx, an unreadable body).</summary>
    Unavailable,
}

/// <summary>The answer of Auth <c>me</c>: the outcome, the current role names and, on failure, a reason code for the log.</summary>
public sealed record AuthMeResult(AuthMeOutcome Outcome, IReadOnlyList<string> Roles, string? FailureReason = null)
{
    public static AuthMeResult WithRoles(IReadOnlyList<string> roles) => new(AuthMeOutcome.Roles, roles);

    public static AuthMeResult Rejected() => new(AuthMeOutcome.Unauthorized, []);

    public static AuthMeResult Failed(string reason) => new(AuthMeOutcome.Unavailable, [], reason);
}

/// <summary>Asks Auth for the current roles of the caller with the caller's own bearer token (ADR-0012 section 2).</summary>
public interface IAuthMeClient
{
    /// <summary>One request, no retry. The token is sent to the configured Auth address only.</summary>
    Task<AuthMeResult> GetRolesAsync(string bearerToken, CancellationToken cancellationToken);
}

/// <summary>
/// <c>GET {AuthApi:BaseUrl}api/auth/me</c> with the caller's bearer token: https only, no redirect, no cookie, 5 seconds, no retry,
/// at most 64 KB read. The caller's token is the only credential; nothing about the answer except the role names is kept, and no
/// failure text is passed on (the reason is a fixed code).
/// </summary>
public sealed class AuthMeClient : IAuthMeClient
{
    private readonly IHttpClientFactory _httpClients;
    private readonly IOptions<AuthApiOptions> _options;
    private readonly TimeSpan _timeout;

    public AuthMeClient(IHttpClientFactory httpClients, IOptions<AuthApiOptions> options)
        : this(httpClients, options, CallTimeout)
    {
    }

    internal AuthMeClient(IHttpClientFactory httpClients, IOptions<AuthApiOptions> options, TimeSpan timeout)
    {
        _httpClients = httpClients;
        _options = options;
        _timeout = timeout;
    }


    /// <summary>The name of the <see cref="HttpClient"/> registration (no redirects, no cookies, 64 KB cap).</summary>
    public const string ClientName = "auth-me";

    /// <summary>The largest answer read.</summary>
    public const long MaxResponseBytes = 64 * 1024;

    /// <summary>The path below the base address of Auth.</summary>
    public const string MePath = "api/auth/me";

    /// <summary>The time allowed for the call.</summary>
    public static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(5);

    private const int MaxRoles = 20;
    private const int MaxRoleLength = 64;
    private const int MaxTokenLength = 8192;

    /// <summary>The client settings: no overall timeout (each call has its own) and the 64 KB response cap.</summary>
    public static void Configure(HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);

        client.Timeout = Timeout.InfiniteTimeSpan;
        client.MaxResponseContentBufferSize = MaxResponseBytes;
    }

    /// <summary>The address of <c>me</c> for a base address (<c>https://host/</c>).</summary>
    public static Uri MeUri(string baseUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);
        return new Uri(new Uri(baseUrl, UriKind.Absolute), MePath);
    }

    /// <summary>True for a compact JWT shape (three base64url parts): the only thing that may be copied into an Authorization header.</summary>
    public static bool IsPlausibleToken(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > MaxTokenLength)
        {
            return false;
        }

        var dots = 0;
        foreach (var c in token)
        {
            if (c == '.')
            {
                dots++;
            }
            else if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            {
                return false;
            }
        }

        return dots == 2;
    }

    public async Task<AuthMeResult> GetRolesAsync(string bearerToken, CancellationToken cancellationToken)
    {
        if (!IsPlausibleToken(bearerToken))
        {
            return AuthMeResult.Rejected();
        }

        var baseUrl = _options.Value.BaseUrl;
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return AuthMeResult.Failed("not-configured");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, MeUri(baseUrl));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

            using var response = await _httpClients.CreateClient(ClientName).SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return AuthMeResult.Rejected();
            }

            if (response.StatusCode != HttpStatusCode.OK)
            {
                return AuthMeResult.Failed("server-error");
            }

            return await ReadRolesAsync(response, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return AuthMeResult.Failed("timeout");
        }
        catch (HttpRequestException)
        {
            return AuthMeResult.Failed("connection-failed");
        }
    }

    private static async Task<AuthMeResult> ReadRolesAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);

            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("roles", out var roles)
                || roles.ValueKind != JsonValueKind.Array)
            {
                return AuthMeResult.Failed("invalid-response");
            }

            var names = new List<string>();
            foreach (var role in roles.EnumerateArray())
            {
                if (names.Count >= MaxRoles)
                {
                    break;
                }

                if (role.ValueKind == JsonValueKind.String && role.GetString() is { Length: > 0 and <= MaxRoleLength } name)
                {
                    names.Add(name);
                }
            }

            return AuthMeResult.WithRoles(names);
        }
        catch (JsonException)
        {
            return AuthMeResult.Failed("invalid-response");
        }
    }
}
