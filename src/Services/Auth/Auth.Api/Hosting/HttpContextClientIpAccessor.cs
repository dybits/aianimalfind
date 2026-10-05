using Auth.Infrastructure.Audit;

namespace Auth.Api.Hosting;

/// <summary>
/// Reads the client IP from the connection. Behind a proxy, <c>ForwardedHeadersMiddleware</c> has already replaced it
/// with the forwarded address, but only for proxies listed in <c>ForwardedHeaders:KnownProxies/KnownIPNetworks</c>.
/// </summary>
internal sealed class HttpContextClientIpAccessor(IHttpContextAccessor accessor) : IClientIpAccessor
{
    internal const string Unknown = "unknown";

    public string GetClientIp() => GetClientIp(accessor.HttpContext);

    /// <summary>The client IP of the request (IPv4-mapped IPv6 addresses become IPv4), or <c>unknown</c>.</summary>
    public static string GetClientIp(HttpContext? context)
    {
        var address = context?.Connection.RemoteIpAddress;
        if (address is null)
        {
            return Unknown;
        }

        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4().ToString() : address.ToString();
    }
}
