using System.Net;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;

namespace Main.Infrastructure.Auth;

/// <summary>
/// Fetches Auth's JWKS document and nothing else: it refuses every address other than <c>{AuthApi:BaseUrl}.well-known/jwks.json</c>,
/// uses https only, follows no redirect, sends no cookie, gives up after five seconds and reads at most 64 KB. Every failure is an
/// <see cref="AuthKeysUnavailableException"/> with a fixed message.
/// </summary>
public sealed class AuthJwksDocumentRetriever(IHttpClientFactory httpClients, IOptions<AuthApiOptions> options) : IDocumentRetriever
{
    /// <summary>The name of the <see cref="HttpClient"/> registration (no redirects, no cookies, 64 KB cap).</summary>
    public const string ClientName = "auth-jwks";

    /// <summary>The largest JWKS document read.</summary>
    public const long MaxDocumentBytes = 64 * 1024;

    /// <summary>The time allowed for one fetch.</summary>
    public static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(5);

    /// <summary>The path of the JWKS document below the base address of Auth.</summary>
    public const string JwksPath = ".well-known/jwks.json";

    /// <summary>The JWKS address for a base address (<c>https://host/</c>).</summary>
    public static Uri JwksUri(string baseUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);
        return new Uri(new Uri(baseUrl, UriKind.Absolute), JwksPath);
    }

    public async Task<string> GetDocumentAsync(string address, CancellationToken cancel)
    {
        var expected = ExpectedUri();
        if (!Uri.TryCreate(address, UriKind.Absolute, out var requested) || requested != expected || requested.Scheme != Uri.UriSchemeHttps)
        {
            throw new AuthKeysUnavailableException("The signing keys may only be fetched from the configured Auth address.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(FetchTimeout);

        try
        {
            var http = httpClients.CreateClient(ClientName);
            using var response = await http.GetAsync(expected, HttpCompletionOption.ResponseContentRead, timeout.Token);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw new AuthKeysUnavailableException("The Auth service did not return its signing keys.");
            }

            return await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new AuthKeysUnavailableException("The Auth service did not answer in time.");
        }
        catch (HttpRequestException exception)
        {
            throw new AuthKeysUnavailableException("The Auth service could not be reached.", exception);
        }
    }

    private Uri ExpectedUri() => JwksUri(options.Value.BaseUrl ?? throw new AuthKeysUnavailableException("The Auth address is not configured."));
}
