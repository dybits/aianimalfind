namespace Auth.Api.Hosting.KeyVault;

/// <summary>Writes the single start-up log line about the vault: names only, never values.</summary>
internal static partial class KeyVaultLoggingExtensions
{
    internal const string LogCategory = "Auth.Api.Hosting.KeyVault";

    /// <summary>Logs event 2201 with the vault host and the names of the configuration keys that were loaded from it.</summary>
    /// <param name="app">The built application (the report was registered by <c>AddAuthKeyVault</c>).</param>
    public static void LogKeyVaultLoaded(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory);
        LogKeyVaultLoaded(logger, app.Services.GetRequiredService<KeyVaultLoadReport>());
    }

    internal static void LogKeyVaultLoaded(ILogger logger, KeyVaultLoadReport report)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(report);

        var configurationKeys = string.Join(", ", report.ConfigurationKeys);
        LogLoaded(logger, report.ConfigurationKeys.Count, report.VaultHost, configurationKeys);
    }

    [LoggerMessage(EventId = 2201, EventName = "KeyVaultConfigurationLoaded", Level = LogLevel.Information, Message = "Loaded {SecretCount} secrets from Azure Key Vault {VaultHost}: {ConfigurationKeys}")]
    private static partial void LogLoaded(ILogger logger, int secretCount, string vaultHost, string configurationKeys);
}
