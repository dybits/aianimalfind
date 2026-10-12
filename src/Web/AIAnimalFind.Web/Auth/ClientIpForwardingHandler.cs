using System.Net;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// Tells Auth the address of the person's browser (<c>X-Forwarded-For</c>), so that Auth's per-IP rate limits and audit
/// see the real client and not Web's own address (ADR-0011 section 6). One place for every Auth call, including the refresh
/// coordinator's. An incoming <c>X-Forwarded-For</c> is never copied: the value always comes from the connection.
/// </summary>
internal sealed class ClientIpForwardingHandler(IHttpContextAccessor accessor) : DelegatingHandler
{
    internal const string HeaderName = "X-Forwarded-For";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        request.Headers.Remove(HeaderName);

        var address = accessor.HttpContext?.Connection.RemoteIpAddress;
        if (address is not null)
        {
            request.Headers.TryAddWithoutValidation(HeaderName, Format(address));
        }

        return base.SendAsync(request, cancellationToken);
    }

    private static string Format(IPAddress address) =>
        (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();
}
