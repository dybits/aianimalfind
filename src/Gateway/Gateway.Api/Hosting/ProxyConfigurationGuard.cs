using Yarp.ReverseProxy.Configuration;

namespace Gateway.Api.Hosting;

/// <summary>A setting of the gateway is missing or unsafe. The message names the route, cluster or key only, never a value.</summary>
internal sealed class GatewayConfigurationException : Exception
{
    public GatewayConfigurationException()
    {
    }

    public GatewayConfigurationException(string message)
        : base(message)
    {
    }

    public GatewayConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Checks the <c>ReverseProxy</c> configuration before the gateway opens a port. The rule of the code base, "every endpoint has an
/// explicit authorization", holds for routes too: a route without a policy, or with an unknown one, stops the start. So does a route
/// outside <c>/api/</c> (the internal routes and the health endpoints of the services must not be reachable through the gateway), a
/// route without a known rate-limit policy, and a cluster without an https destination.
/// </summary>
internal static class ProxyConfigurationGuard
{
    internal const string RequiredPathPrefix = "/api/";

    public static void EnsureValid(IProxyConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var failures = Validate(config.Routes, config.Clusters);
        if (failures.Count > 0)
        {
            throw new GatewayConfigurationException(string.Join(" ", failures));
        }
    }

    internal static IReadOnlyList<string> Validate(IReadOnlyList<RouteConfig> routes, IReadOnlyList<ClusterConfig> clusters)
    {
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(clusters);

        var failures = new List<string>();
        if (routes.Count == 0)
        {
            failures.Add("ReverseProxy:Routes has no route.");
        }

        var clusterIds = clusters.Select(cluster => cluster.ClusterId).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var route in routes)
        {
            var key = $"ReverseProxy:Routes:{route.RouteId}";

            if (route.AuthorizationPolicy is null || !GatewayPolicies.Known.Contains(route.AuthorizationPolicy))
            {
                failures.Add($"{key}:AuthorizationPolicy must be one of: {string.Join(", ", GatewayPolicies.Known.Order(StringComparer.Ordinal))}.");
            }

            if (route.RateLimiterPolicy is null || !GatewayRateLimiting.Known.Contains(route.RateLimiterPolicy))
            {
                failures.Add($"{key}:RateLimiterPolicy must be one of: {string.Join(", ", GatewayRateLimiting.Known.Order(StringComparer.Ordinal))}.");
            }

            if (route.Match.Path is not { } path || !path.StartsWith(RequiredPathPrefix, StringComparison.Ordinal))
            {
                failures.Add($"{key}:Match:Path must start with {RequiredPathPrefix}.");
            }

            if (route.ClusterId is null || !clusterIds.Contains(route.ClusterId))
            {
                failures.Add($"{key}:ClusterId names a cluster that is not configured.");
            }
        }

        foreach (var cluster in clusters)
        {
            var key = $"ReverseProxy:Clusters:{cluster.ClusterId}";
            if (cluster.Destinations is not { Count: > 0 } destinations)
            {
                failures.Add($"{key}:Destinations has no destination.");
                continue;
            }

            foreach (var (name, destination) in destinations)
            {
                if (!IsValidAddress(destination.Address))
                {
                    failures.Add($"{key}:Destinations:{name}:Address must be an absolute https URL with the path '/' and without credentials, query or fragment.");
                }
            }
        }

        return failures;
    }

    internal static bool IsValidAddress(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && string.IsNullOrEmpty(uri.UserInfo)
        && string.IsNullOrEmpty(uri.Query)
        && string.IsNullOrEmpty(uri.Fragment)
        && uri.AbsolutePath == "/";
}
