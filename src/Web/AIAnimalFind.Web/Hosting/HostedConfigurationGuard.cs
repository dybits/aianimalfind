using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// Start-up guards for a hosted run (FEAT-018, ADR-0028), outside Development only: the app must be told its own host name (host filtering behind the
/// platform ingress). A failure is one value-free line that names the configuration key and never a value, and the process exits with
/// code 1. Development is unchanged on purpose.
/// </summary>
internal static class HostedConfigurationGuard
{
    internal const string AllowedHostsKey = "AllowedHosts";

    /// <summary>Checks the hosted configuration. Does nothing in Development.</summary>
    public static void Ensure(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        if (environment.IsDevelopment())
        {
            return;
        }

        EnsureAllowedHosts(configuration);
    }

    /// <summary><c>AllowedHosts</c> must name the host(s) of this app: not empty and no entry with a wildcard (the apps have fixed host names).</summary>
    internal static void EnsureAllowedHosts(IConfiguration configuration)
    {
        var raw = configuration[AllowedHostsKey];
        var entries = (raw ?? string.Empty).Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (entries.Length == 0 || entries.Any(entry => entry.Contains('*', StringComparison.Ordinal)))
        {
            throw new StartupConfigurationException($"{AllowedHostsKey} must list the host name of this app (not empty, no wildcard) outside Development.");
        }
    }
}
