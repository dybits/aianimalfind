using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AIAnimalFind.Observability;

/// <summary>
/// Writes, once at start-up, why telemetry is not going to Azure Monitor: one warning when the connection string is missing or malformed
/// outside Development, and one warning per sampling setting that was out of range. Names only the setting, never a value. The app
/// keeps running and its health is unaffected; Development stays silent.
/// </summary>
internal sealed partial class TelemetryStartupReport : IHostedService
{
    private readonly TelemetrySettings _settings;
    private readonly bool _isDevelopment;
    private readonly ILogger<TelemetryStartupReport> _logger;

    /// <summary>Creates the report.</summary>
    /// <param name="settings">The parsed settings.</param>
    /// <param name="isDevelopment">True in the Development environment.</param>
    /// <param name="logger">The logger.</param>
    public TelemetryStartupReport(TelemetrySettings settings, bool isDevelopment, ILogger<TelemetryStartupReport> logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(logger);

        _settings = settings;
        _isDevelopment = isDevelopment;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            Report();
        }
        catch (Exception)
        {
            // A report about telemetry must never stop the app.
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void Report()
    {
        if (_isDevelopment)
        {
            return;
        }

        switch (_settings.AzureMonitor.State)
        {
            case AzureMonitorState.Missing:
                LogMissing(TelemetrySettings.ConnectionStringKey);
                break;
            case AzureMonitorState.Malformed:
                LogMalformed(TelemetrySettings.ConnectionStringKey);
                break;
            default:
                break;
        }

        foreach (var key in _settings.InvalidSettings)
        {
            LogOutOfRange(key);
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Telemetry export disabled: {SettingName} is missing")]
    private partial void LogMissing(string settingName);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Telemetry export disabled: {SettingName} is malformed")]
    private partial void LogMalformed(string settingName);

    [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "Telemetry setting {SettingName} is out of range, the default is used")]
    private partial void LogOutOfRange(string settingName);
}
