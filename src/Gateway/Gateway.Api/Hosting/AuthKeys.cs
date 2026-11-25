using System.Net;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Gateway.Api.Hosting;

/// <summary>The signing keys of Auth could not be obtained. The message is fixed and carries no address and no key material.</summary>
internal sealed class AuthKeysUnavailableException : Exception
{
    public AuthKeysUnavailableException()
    {
    }

    public AuthKeysUnavailableException(string message)
        : base(message)
    {
    }

    public AuthKeysUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Remembers whether the keys of Auth were ever read. The token handler swallows a failed key fetch and then reports "signing key not
/// found", exactly as it does for a forged key id; this flag tells the two apart: before the first successful fetch there is no key
/// at all, so the failure is an outage of Auth and not a bad token.
/// </summary>
internal sealed class AuthKeysState
{
    private volatile bool _loaded;

    /// <summary>True once a key set was read successfully (the key manager keeps the last good set from then on).</summary>
    public bool Loaded => _loaded;

    public void MarkLoaded() => _loaded = true;
}

/// <summary>
/// Fetches the JWKS document of Auth and nothing else: it refuses every address other than <c>Jwt:JwksUrl</c>, uses https only, follows
/// no redirect, sends no cookie, gives up after thirty seconds (Auth may be cold-starting, ADR-0031) and reads at most 64 KB.
/// </summary>
internal sealed class AuthJwksDocumentRetriever(IHttpClientFactory httpClients, IOptions<GatewayJwtOptions> options) : IDocumentRetriever
{
    /// <summary>The name of the <see cref="HttpClient"/> registration (no redirects, no cookies, 64 KB cap).</summary>
    public const string ClientName = "auth-jwks";

    /// <summary>The largest JWKS document read.</summary>
    public const long MaxDocumentBytes = 64 * 1024;

    /// <summary>The time allowed for one fetch.</summary>
    public static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(30);

    public async Task<string> GetDocumentAsync(string address, CancellationToken cancel)
    {
        if (!Uri.TryCreate(options.Value.JwksUrl, UriKind.Absolute, out var expected)
            || !Uri.TryCreate(address, UriKind.Absolute, out var requested)
            || requested != expected
            || requested.Scheme != Uri.UriSchemeHttps)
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
}

/// <summary>
/// Builds the "configuration" a JwtBearer handler needs from the JWKS document of Auth: the signing keys and nothing else (Auth
/// publishes no OpenID discovery document). Only keys with an id are kept, because a token is matched to its key by <c>kid</c>.
/// </summary>
internal sealed class AuthJwksRetriever(AuthKeysState state) : IConfigurationRetriever<OpenIdConnectConfiguration>
{
    public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(string address, IDocumentRetriever retriever, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(retriever);

        var configuration = Parse(await retriever.GetDocumentAsync(address, cancel));
        state.MarkLoaded();
        return configuration;
    }

    /// <summary>Reads a JWKS document into a configuration that holds its signing keys.</summary>
    internal static OpenIdConnectConfiguration Parse(string document)
    {
        JsonWebKeySet keySet;
        try
        {
            keySet = new JsonWebKeySet(document);
        }
        catch (ArgumentException exception)
        {
            throw new AuthKeysUnavailableException("The signing keys of the Auth service are not a valid key set.", exception);
        }

        var configuration = new OpenIdConnectConfiguration();
        foreach (var key in keySet.GetSigningKeys().Where(key => !string.IsNullOrEmpty(key.KeyId)))
        {
            configuration.SigningKeys.Add(key);
        }

        return configuration.SigningKeys.Count > 0
            ? configuration
            : throw new AuthKeysUnavailableException("The Auth service published no usable signing key.");
    }
}
