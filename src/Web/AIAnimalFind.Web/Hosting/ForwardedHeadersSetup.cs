using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// Trusts <c>X-Forwarded-For</c>/<c>X-Forwarded-Proto</c> only from the proxies listed in
/// <c>ForwardedHeaders:KnownProxies</c> / <c>ForwardedHeaders:KnownIPNetworks</c>. With nothing configured the
/// framework default applies (loopback proxies only), so a remote client cannot spoof its IP to escape the rate limits.
/// Web is the first hop behind the Container Apps ingress (FEAT-018, ADR-0028): <c>ForwardedHeaders:ForwardLimit</c> stays 1, so only the
/// rightmost entry (appended by the platform) is read and anything a client put to the left is never looked at. This is the fourth copy of
/// the pattern (gateway, Auth, Main, Web): one per app by design (ADR-0004, recorded debt).
/// </summary>
internal static partial class ForwardedHeadersSetup
{
    public const string SectionName = "ForwardedHeaders";
    internal const string KnownProxiesKey = SectionName + ":KnownProxies";
    internal const string KnownNetworksKey = SectionName + ":KnownIPNetworks";

    /// <summary>How many <c>X-Forwarded-For</c> entries are read from the right (FEAT-018, ADR-0028). Default 1; 1 to 3.</summary>
    internal const string ForwardLimitKey = SectionName + ":ForwardLimit";
    internal const int DefaultForwardLimit = 1;
    internal const int MaxForwardLimit = 3;

    public static IServiceCollection AddWebForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        var proxies = configuration.GetSection(KnownProxiesKey).Get<string[]>() ?? [];
        var networks = configuration.GetSection(KnownNetworksKey).Get<string[]>() ?? [];

        var limit = ReadForwardLimit(configuration);

        // An unsafe setting ends the start (one value-free line) instead of surfacing when the first request reads the options.
        Configure(new ForwardedHeadersOptions(), proxies, networks, limit);
        services.Configure<ForwardedHeadersOptions>(options => Configure(options, proxies, networks, limit));

        return services;
    }

    /// <summary>
    /// Logs a start-up warning outside Development when no trusted proxy is configured. Behind a non-loopback ingress
    /// (for example Container Apps) every client then shares the ingress address, and with it one rate-limit partition.
    /// Returns <see langword="true"/> when the warning was written.
    /// </summary>
    public static bool WarnIfNoTrustedProxy(ILogger logger, IHostEnvironment environment, IConfiguration configuration)
    {
        if (environment.IsDevelopment() || HasTrustedProxies(configuration))
        {
            return false;
        }

        LogNoTrustedProxy(logger, KnownProxiesKey, KnownNetworksKey);
        return true;
    }

    /// <summary>
    /// Logs one start-up information line with how many proxies and networks are trusted and the forward limit (counts only, no address), so a
    /// hosted start shows at a glance whether the trust list reached the app (FEAT-018).
    /// </summary>
    public static void LogTrustedSummary(ILogger logger, IConfiguration configuration)
    {
        var count = (configuration.GetSection(KnownProxiesKey).Get<string[]>() ?? []).Length
            + (configuration.GetSection(KnownNetworksKey).Get<string[]>() ?? []).Length;
        var limit = int.TryParse(configuration[ForwardLimitKey], NumberStyles.None, CultureInfo.InvariantCulture, out var configured) ? configured : DefaultForwardLimit;
        LogTrustedProxySummary(logger, count, limit);
    }

    /// <summary>The only address space a trusted proxy network may lie in (ADR-0028): RFC 1918, carrier-grade NAT, IPv6 unique local and loopback.</summary>
    private static readonly System.Net.IPNetwork[] _allowedSpace =
    [
        System.Net.IPNetwork.Parse("10.0.0.0/8"),
        System.Net.IPNetwork.Parse("172.16.0.0/12"),
        System.Net.IPNetwork.Parse("192.168.0.0/16"),
        System.Net.IPNetwork.Parse("100.64.0.0/10"),
        System.Net.IPNetwork.Parse("fc00::/7"),
        System.Net.IPNetwork.Parse("127.0.0.0/8"),
        System.Net.IPNetwork.Parse("::1/128"),
    ];

    /// <summary>True when the whole network lies inside one allowed range, so two wide halves (0.0.0.0/1 and 128.0.0.0/1) cannot add up to trust-all.</summary>
    internal static bool IsInsideAllowedSpace(System.Net.IPNetwork network) =>
        _allowedSpace.Any(range => range.Contains(network.BaseAddress) && network.PrefixLength >= range.PrefixLength);

    internal static int ReadForwardLimit(IConfiguration configuration)
    {
        var raw = configuration[ForwardLimitKey];
        if (string.IsNullOrWhiteSpace(raw))
        {
            return DefaultForwardLimit;
        }

        return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var limit)
            ? limit
            : throw new StartupConfigurationException($"{ForwardLimitKey} must be a whole number from 1 to {MaxForwardLimit}.");
    }

    internal static bool HasTrustedProxies(IConfiguration configuration) =>
        (configuration.GetSection(KnownProxiesKey).Get<string[]>() ?? []).Length > 0
        || (configuration.GetSection(KnownNetworksKey).Get<string[]>() ?? []).Length > 0;

    [LoggerMessage(EventId = 7702, Level = LogLevel.Warning, Message = "No trusted proxy is configured ({ProxiesKey}, {NetworksKey}). Behind a proxy or ingress all clients share its address and one rate-limit partition; only loopback proxies are trusted.")]
    private static partial void LogNoTrustedProxy(ILogger logger, string proxiesKey, string networksKey);

    internal static void Configure(ForwardedHeadersOptions options, IReadOnlyCollection<string> knownProxies, IReadOnlyCollection<string> knownNetworks, int forwardLimit = DefaultForwardLimit)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (forwardLimit is < 1 or > MaxForwardLimit)
        {
            throw new StartupConfigurationException($"{ForwardLimitKey} must be a whole number from 1 to {MaxForwardLimit}.");
        }

        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = forwardLimit;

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
                : throw new InvalidOperationException($"Configuration '{KnownProxiesKey}' contains an invalid IP address."));
        }

        foreach (var network in knownNetworks)
        {
            var parsed = System.Net.IPNetwork.TryParse(network, out var value)
                ? value
                : throw new StartupConfigurationException($"{KnownNetworksKey} contains an invalid network in CIDR notation.");

            // Only private space may be trusted (SEC-018-05): a /0, or two /1 halves, would let any client choose the address the rate limits and the audit see.
            options.KnownIPNetworks.Add(IsInsideAllowedSpace(parsed)
                ? parsed
                : throw new StartupConfigurationException($"{KnownNetworksKey} may only contain private, carrier-grade NAT, unique local or loopback networks."));
        }
    }

    [LoggerMessage(EventId = 7701, Level = LogLevel.Information, Message = "Forwarded headers: trusted proxy networks: {NetworkCount}, forward limit: {ForwardLimit}.")]
    private static partial void LogTrustedProxySummary(ILogger logger, int networkCount, int forwardLimit);
}
