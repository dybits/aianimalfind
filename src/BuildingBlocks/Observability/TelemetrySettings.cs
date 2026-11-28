using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace AIAnimalFind.Observability;

/// <summary>Whether the Application Insights connection string is usable.</summary>
internal enum AzureMonitorState
{
    /// <summary>The setting is absent or blank: nothing is exported to Azure Monitor.</summary>
    Missing,

    /// <summary>The setting is present but is not a connection string with a GUID key and an https ingestion endpoint.</summary>
    Malformed,

    /// <summary>The setting is well-formed: the Azure Monitor exporters are registered.</summary>
    Ok,
}

/// <summary>
/// The Application Insights connection string, parsed. Not a credential (the instrumentation key is an identifier, local auth is off),
/// but it is still never printed: <see cref="ToString"/> shows the state only.
/// </summary>
internal sealed class AzureMonitorSetting
{
    private AzureMonitorSetting(AzureMonitorState state, string? connectionString, Uri? endpoint)
    {
        State = state;
        ConnectionString = connectionString;
        Endpoint = endpoint;
    }

    /// <summary>The state of the setting.</summary>
    public AzureMonitorState State { get; }

    /// <summary>The raw value, only when <see cref="State"/> is <see cref="AzureMonitorState.Ok"/>.</summary>
    public string? ConnectionString { get; }

    /// <summary>The ingestion endpoint, only when <see cref="State"/> is <see cref="AzureMonitorState.Ok"/>.</summary>
    public Uri? Endpoint { get; }

    /// <summary>True when the exporters should be registered.</summary>
    public bool IsOk => State == AzureMonitorState.Ok;

    /// <summary>Parses the raw setting value.</summary>
    /// <param name="value">The raw value (may be null).</param>
    /// <returns>The parsed setting.</returns>
    public static AzureMonitorSetting Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new AzureMonitorSetting(AzureMonitorState.Missing, null, null);
        }

        string? key = null;
        string? endpoint = null;
        foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = part.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                continue;
            }

            var name = part[..separator].Trim();
            var content = part[(separator + 1)..].Trim();
            if (name.Equals("InstrumentationKey", StringComparison.OrdinalIgnoreCase))
            {
                key = content;
            }
            else if (name.Equals("IngestionEndpoint", StringComparison.OrdinalIgnoreCase))
            {
                endpoint = content;
            }
        }

        if (key is not null
            && Guid.TryParse(key, out _)
            && endpoint is not null
            && Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps)
        {
            return new AzureMonitorSetting(AzureMonitorState.Ok, value, uri);
        }

        return new AzureMonitorSetting(AzureMonitorState.Malformed, null, null);
    }

    /// <inheritdoc />
    public override string ToString() => $"AzureMonitorSetting {{ State = {State} }}";
}

/// <summary>What the configuration asks of the telemetry. Contains no secret and never prints the connection string.</summary>
internal sealed class TelemetrySettings
{
    /// <summary>The standard OpenTelemetry setting that names the collector; its presence turns the OTLP exporter on.</summary>
    public const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>The key that turns the console exporter on (<c>true</c>/<c>false</c>).</summary>
    public const string ConsoleExporterKey = "Telemetry:ConsoleExporter";

    /// <summary>The Application Insights connection string setting (set by Bicep on the Container Apps).</summary>
    public const string ConnectionStringKey = "APPLICATIONINSIGHTS_CONNECTION_STRING";

    /// <summary>Share of traces kept by the ratio test, 0 &lt; r &lt;= 1.</summary>
    public const string SamplingRatioKey = "Telemetry:SamplingRatio";

    /// <summary>Traces per second one process may export (token bucket refill rate).</summary>
    public const string MaxTracesPerSecondKey = "Telemetry:MaxTracesPerSecond";

    /// <summary>Default sampling ratio.</summary>
    public const double DefaultSamplingRatio = 1.0;

    /// <summary>Default export rate in traces per second.</summary>
    public const double DefaultMaxTracesPerSecond = 1.0;

    /// <summary>Smallest accepted export rate.</summary>
    public const double MinMaxTracesPerSecond = 0.1;

    /// <summary>Largest accepted export rate.</summary>
    public const double MaxMaxTracesPerSecond = 100.0;

    /// <summary>Spans and metrics are sent to an OTLP collector.</summary>
    public bool OtlpExporter { get; init; }

    /// <summary>Spans are written to the console.</summary>
    public bool ConsoleExporter { get; init; }

    /// <summary>The Azure Monitor connection string state.</summary>
    public AzureMonitorSetting AzureMonitor { get; init; } = AzureMonitorSetting.Parse(null);

    /// <summary>Share of traces kept by the ratio test.</summary>
    public double SamplingRatio { get; init; } = DefaultSamplingRatio;

    /// <summary>Traces per second one process may export.</summary>
    public double MaxTracesPerSecond { get; init; } = DefaultMaxTracesPerSecond;

    /// <summary>The configuration keys (names only, never values) whose value was out of range and replaced by the default.</summary>
    public IReadOnlyList<string> InvalidSettings { get; init; } = [];

    /// <summary>Reads the settings. Nothing is exported by default.</summary>
    /// <param name="configuration">The configuration of the host.</param>
    /// <returns>The settings.</returns>
    public static TelemetrySettings From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var invalid = new List<string>();
        var ratio = ReadNumber(configuration[SamplingRatioKey], DefaultSamplingRatio, 0, 1, minExclusive: true, SamplingRatioKey, invalid);
        var rate = ReadNumber(configuration[MaxTracesPerSecondKey], DefaultMaxTracesPerSecond, MinMaxTracesPerSecond, MaxMaxTracesPerSecond, minExclusive: false, MaxTracesPerSecondKey, invalid);

        return new TelemetrySettings
        {
            OtlpExporter = !string.IsNullOrWhiteSpace(configuration[OtlpEndpointKey]),
            ConsoleExporter = bool.TryParse(configuration[ConsoleExporterKey], out var console) && console,
            AzureMonitor = AzureMonitorSetting.Parse(configuration[ConnectionStringKey]),
            SamplingRatio = ratio,
            MaxTracesPerSecond = rate,
            InvalidSettings = invalid,
        };
    }

    /// <inheritdoc />
    public override string ToString() =>
        $"TelemetrySettings {{ Otlp = {OtlpExporter}, Console = {ConsoleExporter}, AzureMonitor = {AzureMonitor.State}, SamplingRatio = {SamplingRatio}, MaxTracesPerSecond = {MaxTracesPerSecond} }}";

    private static double ReadNumber(string? raw, double fallback, double min, double max, bool minExclusive, string key, List<string> invalid)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && double.IsFinite(value)
            && (minExclusive ? value > min : value >= min)
            && value <= max)
        {
            return value;
        }

        invalid.Add(key);
        return fallback;
    }
}
