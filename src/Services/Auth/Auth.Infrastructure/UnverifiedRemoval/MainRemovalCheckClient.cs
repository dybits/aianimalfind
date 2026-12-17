using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Tokens;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.UnverifiedRemoval;

/// <summary>
/// Typed HTTP client for <c>GET /internal/users/{userId}/removal-check</c> on Main (FEAT-040, ADR-0043). The primary handler follows no redirect and keeps
/// no cookie (the handler of <c>AddAuthErasure</c>); the response is capped at 16 KB; there is no retry here; every call mints its own token for exactly that
/// user with the scope <c>users.removal-check</c> only (<see cref="IServiceTokenIssuer.IssueRemovalCheckToken"/>). Neither the token nor a body is ever logged.
/// <para>
/// <b>Only</b> HTTP 200 with a JSON object whose <c>keep</c> is the boolean <c>false</c> and whose <c>reason</c> is <c>None</c> is <see cref="RemovalAnswerKind.Unused"/>.
/// Every other answer is <see cref="RemovalAnswerKind.Unclear"/> or a clear "keep", and both keep the account: any other status (also 2xx and 3xx), another media
/// type, a body that is not that object, a timeout, a refused connection, a missing base address, a failing token issuer.
/// </para>
/// </summary>
public sealed class MainRemovalCheckClient(
    HttpClient http,
    IServiceTokenIssuer tokens,
    IOptions<ErasureOptions> options,
    TimeProvider timeProvider,
    ILogger<MainRemovalCheckClient> logger) : IMainRemovalCheck
{
    /// <summary>The largest response body that is read.</summary>
    public const int MaxResponseBytes = 16 * 1024;

    public async Task<RemovalCheckAnswer> CheckAsync(Guid userId, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = new CancellationTokenSource(options.Value.MainCallTimeout, timeProvider);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

            using var request = new HttpRequestMessage(HttpMethod.Get, string.Create(CultureInfo.InvariantCulture, $"internal/users/{userId:D}/removal-check"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.IssueRemovalCheckToken(userId));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                UnverifiedRemovalLog.MainAnswerUnclear(logger, "status-" + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
                return RemovalCheckAnswer.Unclear;
            }

            return await ReadAsync(response, linked.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // By design: nothing the call throws may be read as "unused"; every failure keeps the account.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            UnverifiedRemovalLog.MainAnswerUnclear(logger, "exception-" + exception.GetType().Name);
            return RemovalCheckAnswer.Unclear;
        }
    }

    private async Task<RemovalCheckAnswer> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (!string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            UnverifiedRemovalLog.MainAnswerUnclear(logger, "media-type");
            return RemovalCheckAnswer.Unclear;
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        if (bytes.Length is 0 or > MaxResponseBytes)
        {
            UnverifiedRemovalLog.MainAnswerUnclear(logger, "body-size");
            return RemovalCheckAnswer.Unclear;
        }

        var answer = Parse(bytes);
        if (answer.Kind == RemovalAnswerKind.Unclear)
        {
            UnverifiedRemovalLog.MainAnswerUnclear(logger, "body");
        }

        return answer;
    }

    /// <summary>The strict reading of the body. Anything that is not exactly one of the four clear answers is unclear.</summary>
    internal static RemovalCheckAnswer Parse(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("keep", out var keep)
                || !root.TryGetProperty("reason", out var reasonElement)
                || reasonElement.ValueKind != JsonValueKind.String)
            {
                return RemovalCheckAnswer.Unclear;
            }

            var reason = reasonElement.GetString();
            return keep.ValueKind switch
            {
                JsonValueKind.False when string.Equals(reason, nameof(RemovalKeepReason.None), StringComparison.Ordinal) => RemovalCheckAnswer.Unused,
                JsonValueKind.True when string.Equals(reason, nameof(RemovalKeepReason.Listing), StringComparison.Ordinal) => RemovalCheckAnswer.Keep(RemovalKeepReason.Listing),
                JsonValueKind.True when string.Equals(reason, nameof(RemovalKeepReason.ContactRequest), StringComparison.Ordinal) => RemovalCheckAnswer.Keep(RemovalKeepReason.ContactRequest),
                JsonValueKind.True when string.Equals(reason, nameof(RemovalKeepReason.VerifiedInMain), StringComparison.Ordinal) => RemovalCheckAnswer.Keep(RemovalKeepReason.VerifiedInMain),
                _ => RemovalCheckAnswer.Unclear,
            };
        }
        catch (JsonException)
        {
            return RemovalCheckAnswer.Unclear;
        }
    }
}
