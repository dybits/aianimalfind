using Microsoft.IdentityModel.Protocols;

namespace Auth.Infrastructure.Google;

/// <summary>
/// Fetches the two documents of Google's key discovery (the OpenID Connect metadata and the JWKS it points to) and nothing
/// else: only <see cref="GoogleSigningKeySource.MetadataAddress"/> and HTTPS addresses on <see cref="JwksHost"/> are accepted
/// (the <c>jwks_uri</c> of a tampered or unexpected metadata document is never followed), the answer must be a success, and
/// no more than <see cref="MaxResponseBytes"/> are read, so an unexpectedly large body cannot exhaust memory.
/// </summary>
public sealed class GoogleDocumentRetriever(HttpClient httpClient) : IDocumentRetriever
{
    /// <summary>The largest accepted document. Google's metadata and JWKS are a few KB.</summary>
    public const int MaxResponseBytes = 64 * 1024;

    /// <summary>The only host the <c>jwks_uri</c> may point to.</summary>
    public const string JwksHost = "www.googleapis.com";

    public async Task<string> GetDocumentAsync(string address, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (!IsAllowed(address))
        {
            throw new IOException("The address is not one of Google's key discovery addresses.");
        }

        using var response = await httpClient.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength > MaxResponseBytes)
        {
            throw new IOException("The response is larger than the accepted maximum.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancel);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancel)) > 0)
        {
            if (buffer.Length + read > MaxResponseBytes)
            {
                throw new IOException("The response is larger than the accepted maximum.");
            }

            buffer.Write(chunk, 0, read);
        }

        return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>True for the constant metadata address and for an HTTPS address (default port) on <see cref="JwksHost"/>.</summary>
    internal static bool IsAllowed(string address)
    {
        if (string.Equals(address, GoogleSigningKeySource.MetadataAddress, StringComparison.Ordinal))
        {
            return true;
        }

        return Uri.TryCreate(address, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.IsDefaultPort
            && string.IsNullOrEmpty(uri.UserInfo)
            && string.Equals(uri.Host, JwksHost, StringComparison.OrdinalIgnoreCase);
    }
}
