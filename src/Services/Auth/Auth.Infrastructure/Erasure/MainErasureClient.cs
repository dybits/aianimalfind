using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Auth.Infrastructure.Tokens;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Erasure;

/// <summary>The answer of Main to one erase call.</summary>
/// <param name="Succeeded">Main answered 200: its data of the user is erased (idempotent: a repeat answers zeros).</param>
/// <param name="Failure">Why the call failed (only when <paramref name="Succeeded"/> is false).</param>
/// <param name="ListingsErased">Listings Main erased in this call (0 when the body was unreadable; informational).</param>
/// <param name="PhotoFoldersPending">Photo folders handed to Main's own retrier (informational).</param>
public sealed record MainErasureResult(bool Succeeded, DeliveryFailureKind? Failure, int ListingsErased = 0, int PhotoFoldersPending = 0)
{
    /// <summary>A confirmed erasure.</summary>
    public static MainErasureResult Ok(int listingsErased, int photoFoldersPending) => new(true, null, listingsErased, photoFoldersPending);

    /// <summary>A failed call.</summary>
    public static MainErasureResult Failed(DeliveryFailureKind kind) => new(false, kind);
}

/// <summary>Calls Main's internal erasure route with a fresh service token.</summary>
public interface IMainErasureClient
{
    /// <summary>
    /// One call, bounded by <c>Erasure:MainCallTimeout</c>. Delivery problems are returned as a <see cref="MainErasureResult"/>; only a
    /// cancellation by <paramref name="cancellationToken"/> throws.
    /// </summary>
    Task<MainErasureResult> EraseAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>
/// Typed HTTP client for <c>POST /internal/users/{userId}/erasure</c> on Main (ADR-0021). The primary handler follows no redirect and
/// keeps no cookie; the response is capped at 16 KB; there is no retry here (the retrier owns retries); every call mints its own
/// service token for exactly that user (<see cref="IServiceTokenIssuer"/>). Neither the token nor a response body is ever logged.
/// </summary>
public sealed class MainErasureClient(
    HttpClient http,
    IServiceTokenIssuer tokens,
    IOptions<ErasureOptions> options,
    TimeProvider timeProvider) : IMainErasureClient
{
    /// <summary>The name of the configured <see cref="HttpClient"/>.</summary>
    public const string HttpClientName = "MainErasure";

    /// <summary>The largest response body that is read.</summary>
    public const int MaxResponseBytes = 16 * 1024;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public async Task<MainErasureResult> EraseAsync(Guid userId, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(options.Value.MainCallTimeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

        using var request = new HttpRequestMessage(HttpMethod.Post, string.Create(CultureInfo.InvariantCulture, $"internal/users/{userId:D}/erasure"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.IssueErasureToken(userId));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token);

            return response.StatusCode switch
            {
                HttpStatusCode.OK => await ReadSuccessAsync(response, linked.Token),
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => MainErasureResult.Failed(DeliveryFailureKind.Refused),
                _ => MainErasureResult.Failed(DeliveryFailureKind.HttpStatus),
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Not the caller's cancellation: the call ran into Erasure:MainCallTimeout.
            return MainErasureResult.Failed(DeliveryFailureKind.Timeout);
        }
        catch (HttpRequestException)
        {
            return MainErasureResult.Failed(DeliveryFailureKind.Unreachable);
        }
    }

    private static async Task<MainErasureResult> ReadSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        // A 200 is the confirmation. A body that cannot be read changes nothing: the counts are informational only.
        try
        {
            var body = await response.Content.ReadFromJsonAsync<EraseWire>(_json, cancellationToken);
            return body is null ? MainErasureResult.Ok(0, 0) : MainErasureResult.Ok(body.ListingsErased, body.PhotoFoldersPending);
        }
        catch (JsonException)
        {
            return MainErasureResult.Ok(0, 0);
        }
        catch (NotSupportedException)
        {
            return MainErasureResult.Ok(0, 0);
        }
    }

    /// <summary>Auth's private copy of Main's response shape (service-to-service DTOs are not shared contracts).</summary>
    private sealed record EraseWire(int ListingsErased, int PhotoFoldersPending);
}
