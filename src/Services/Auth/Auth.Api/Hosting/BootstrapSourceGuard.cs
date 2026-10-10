using Auth.Infrastructure.Roles;
using Microsoft.Extensions.Configuration.CommandLine;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Memory;

namespace Auth.Api.Hosting;

/// <summary>
/// Keeps the bootstrap email (<c>RoleManagement:BootstrapAdminEmail</c>) out of every configuration file (DQ3). The value is personal
/// data and must never be committed: it may come only from an environment variable or the command line, which is why start-up fails
/// when any provider other than the environment variables, the command line or in-memory configuration (tests) holds the key, even
/// with an empty value (an allow-list: appsettings*.json, user secrets, INI/XML, a chained configuration over a file, a remote store).
/// It runs first, before the Key Vault is touched, so the failure is offline. Only the key and the kind of source are reported, never
/// the value.
/// </summary>
internal static class BootstrapSourceGuard
{
    /// <summary>Throws <see cref="StartupConfigurationException"/> when a provider that is not an allowed source holds the bootstrap key.</summary>
    /// <param name="configuration">The configuration built so far; its providers are inspected and no value is read out.</param>
    public static void Ensure(IConfigurationRoot configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        foreach (var provider in configuration.Providers.Where(provider => !IsAllowedSource(provider)))
        {
            if (provider.TryGet(BootstrapAdminOptions.ConfigurationKey, out _))
            {
                throw new StartupConfigurationException(
                    $"Configuration '{BootstrapAdminOptions.ConfigurationKey}' must be set only by an environment variable " +
                    $"(RoleManagement__BootstrapAdminEmail) or the command line, but it is set in {Describe(provider)}. Remove it there.");
            }
        }
    }

    /// <summary>
    /// The allow-list: environment variables and the command line (the real sources) and in-memory configuration (how tests set it).
    /// Every other provider that holds the key fails the start: a file, a stream, a chained configuration over a file, a remote store.
    /// </summary>
    private static bool IsAllowedSource(IConfigurationProvider provider) =>
        provider is EnvironmentVariablesConfigurationProvider or CommandLineConfigurationProvider or MemoryConfigurationProvider;

    private static string Describe(IConfigurationProvider provider) => provider switch
    {
        FileConfigurationProvider { Source.Path: { Length: > 0 } path } => $"the file '{Path.GetFileName(path)}'",
        FileConfigurationProvider or StreamConfigurationProvider => "a configuration file",
        _ => $"configuration provider '{provider.GetType().Name}'",
    };
}
