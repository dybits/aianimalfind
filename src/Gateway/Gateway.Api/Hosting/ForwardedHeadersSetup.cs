using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Gateway.Api.Hosting;

/// <summary>
/// Trusts <c>X-Forwarded-For</c>/<c>X-Forwarded-Proto</c> only from the proxies listed in
/// <c>ForwardedHeaders:KnownProxies</c> / <c>ForwardedHeaders:KnownIPNetworks</c>. With nothing configured the framework default
/// applies (loopback proxies only: Web on the same machine), so a remote client cannot spoof its IP to escape the rate limits.
/// The address read here is what the gateway passes on to the services as the one <c>X-Forwarded-For</c> value.
/// </summary>
internal static partial class ForwardedHeadersSetup
{
    public const string SectionName = "ForwardedHeaders";
    internal const string KnownProxiesKey = SectionName + ":KnownProxies";
    internal const string KnownNetworksKey = SectionName + ":KnownIPNetworks";

    public static IServiceCollection AddGatewayForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        var proxies = configuration.GetSection(KnownProxiesKey).Get<string[]>() ?? [];
        var networks = configuration.GetSection(KnownNetworksKey).Get<string[]>() ?? [];

        services.Configure<ForwardedHeadersOptions>(options => Configure(options, proxies, networks));

        return services;
    }

    /// <summary>Logs a start-up warning outside Development when no trusted proxy is configured. Returns true when it was written.</summary>
    public static bool WarnIfNoTrustedProxy(ILogger logger, IHostEnvironment environment, IConfiguration configuration)
    {
        if (environment.IsDevelopment() || HasTrustedProxies(configuration))
        {
            return false;
        }

        LogNoTrustedProxy(logger, KnownProxiesKey, KnownNetworksKey);
        return true;
    }

    internal static bool HasTrustedProxies(IConfiguration configuration) =>
        (configuration.GetSection(KnownProxiesKey).Get<string[]>() ?? []).Length > 0
        || (configuration.GetSection(KnownNetworksKey).Get<string[]>() ?? []).Length > 0;

    internal static void Configure(ForwardedHeadersOptions options, IReadOnlyCollection<string> knownProxies, IReadOnlyCollection<string> knownNetworks)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;

        if (knownProxies.Count == 0 && knownNetworks.Count == 0)
        {
            return;
        }

        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();

        foreach (var proxy in knownProxies)
        {
            options.KnownProxies.Add(IPAddress.TryParse(proxy, out var address)
                ? address
                : throw new GatewayConfigurationException($"{KnownProxiesKey} contains an invalid IP address."));
        }

        foreach (var network in knownNetworks)
        {
            options.KnownIPNetworks.Add(System.Net.IPNetwork.TryParse(network, out var parsed)
                ? parsed
                : throw new GatewayConfigurationException($"{KnownNetworksKey} contains an invalid network in CIDR notation."));
        }
    }

    [LoggerMessage(EventId = 9003, Level = LogLevel.Warning, Message = "No trusted proxy is configured ({ProxiesKey}, {NetworksKey}). Behind a proxy or ingress all clients share its address and one rate-limit partition; only loopback proxies are trusted.")]
    private static partial void LogNoTrustedProxy(ILogger logger, string proxiesKey, string networksKey);
}
