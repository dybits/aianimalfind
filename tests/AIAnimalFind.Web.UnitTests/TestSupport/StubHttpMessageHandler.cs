using System.Net;
using System.Text;

namespace AIAnimalFind.Web.UnitTests.TestSupport;

/// <summary>What a stubbed Auth endpoint saw: the request is disposed after the call, so the parts a test needs are copied.</summary>
internal sealed record RecordedRequest(HttpMethod Method, Uri? Uri, string? Authorization, IReadOnlyDictionary<string, string> Headers, string? Body);

/// <summary>An <see cref="HttpMessageHandler"/> that answers from a delegate and records every request (no network).</summary>
internal sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    private readonly List<RecordedRequest> _requests = [];

    public IReadOnlyList<RecordedRequest> Requests => _requests;

    public static StubHttpMessageHandler Responding(HttpStatusCode status, string? json = null, string? retryAfter = null) =>
        new((_, _) => Task.FromResult(Reply(status, json, retryAfter)));

    public static HttpResponseMessage Reply(HttpStatusCode status, string? json = null, string? retryAfter = null)
    {
        var response = new HttpResponseMessage(status);
        if (json is not null)
        {
            response.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        if (retryAfter is not null)
        {
            response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
        }

        return response;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        _requests.Add(new RecordedRequest(request.Method, request.RequestUri, request.Headers.Authorization?.ToString(), headers, body));

        return await respond(request, cancellationToken);
    }
}
