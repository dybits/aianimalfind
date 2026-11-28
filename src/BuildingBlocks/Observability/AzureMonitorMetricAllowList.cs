using System.Diagnostics.Metrics;

namespace AIAnimalFind.Observability;

/// <summary>
/// The metrics that go to Azure Monitor (cost, FEAT-021 US-5): request duration of the server and of the HTTP client, and the
/// platform's own meters. Everything else (runtime, Kestrel, connection and so on) is dropped by a view, only in Azure Monitor mode.
/// </summary>
internal static class AzureMonitorMetricAllowList
{
    private const string MeterPrefix = "AIAnimalFind.";

    /// <summary>True when the instrument may be exported.</summary>
    /// <param name="instrument">The instrument.</param>
    /// <returns>Whether it is on the allow-list.</returns>
    public static bool IsAllowed(Instrument instrument)
    {
        ArgumentNullException.ThrowIfNull(instrument);

        return instrument.Name is "http.server.request.duration" or "http.client.request.duration"
            || instrument.Meter.Name.StartsWith(MeterPrefix, StringComparison.Ordinal);
    }
}
