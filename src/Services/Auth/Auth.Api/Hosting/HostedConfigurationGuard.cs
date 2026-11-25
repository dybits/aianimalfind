using Auth.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Auth.Api.Hosting;

/// <summary>
/// Start-up guards for a hosted run (FEAT-018, ADR-0028), outside Development only: the app must be told its own host name (host filtering behind the
/// platform ingress), the database sign-in must use the managed identity (no user id, no password) and the issuer must be an https address. A failure is one value-free line that names the configuration key and never a value, and the process exits with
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

        EnsureNoDevelopmentOverride(configuration);
        EnsureAllowedHosts(configuration);
        EnsureManagedIdentitySql(configuration, "AuthDb");
        EnsureHttpsUrl(configuration, "Jwt:Issuer");
    }

    /// <summary>The Development-only database override (ADR-0032) must not exist outside Development, whatever its source or value.</summary>
    internal static void EnsureNoDevelopmentOverride(IConfiguration configuration)
    {
        if (configuration.GetSection(AuthDatabaseOptions.DevelopmentOverrideKey).Exists())
        {
            throw new StartupConfigurationException($"{AuthDatabaseOptions.DevelopmentOverrideKey} must not be set outside Development.");
        }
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

    /// <summary>
    /// The SQL connection string must sign in with the app's managed identity and carry no credential (SEC-F2-02): <c>Authentication=Active Directory
    /// Managed Identity</c>, no user id, no password. A missing value is left to the options validation that follows.
    /// </summary>
    internal static void EnsureManagedIdentitySql(IConfiguration configuration, string name)
    {
        var key = "ConnectionStrings:" + name;
        var value = configuration.GetConnectionString(name);
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(value);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            throw new StartupConfigurationException($"{key} is not a valid connection string.");
        }

        if (!string.IsNullOrEmpty(builder.UserID) || !string.IsNullOrEmpty(builder.Password) || builder.IntegratedSecurity)
        {
            throw new StartupConfigurationException($"{key} must not contain a user id, a password or integrated security outside Development.");
        }

        if (builder.Authentication is not (SqlAuthenticationMethod.ActiveDirectoryManagedIdentity or SqlAuthenticationMethod.ActiveDirectoryMSI))
        {
            throw new StartupConfigurationException($"{key} must use Authentication=Active Directory Managed Identity outside Development.");
        }
    }

    /// <summary><c>Jwt:Issuer</c> is the public https address of Auth (the gateway and Main compare it, Main reads it as a URL).</summary>
    internal static void EnsureHttpsUrl(IConfiguration configuration, string key)
    {
        if (!Uri.TryCreate(configuration[key], UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new StartupConfigurationException($"{key} must be an absolute https URL outside Development.");
        }
    }
}
