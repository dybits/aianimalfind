using System.Diagnostics.Tracing;
using Microsoft.Extensions.Logging;

namespace AIAnimalFind.Observability;

/// <summary>
/// Listens to the diagnostics of the Azure Monitor exporter (for example a 403 while the role assignment has not propagated yet) and turns
/// them into at most one warning per five minutes per process. The log line names the event id and name only: the payload can contain
/// URLs and messages. Registered only when the Azure Monitor path is on; disposed with the host.
/// </summary>
internal sealed partial class AzureMonitorExporterDiagnostics : EventListener
{
    /// <summary>The name of the event source of the exporter.</summary>
    public const string EventSourceName = "OpenTelemetry-AzureMonitor-Exporter";

    /// <summary>The minimum time between two warnings.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    private readonly List<EventSource> _pending = [];
    private readonly Lock _gate = new();
    private ILogger<AzureMonitorExporterDiagnostics>? _logger;
    private WarningThrottle? _throttle;

    /// <summary>Creates the listener and starts listening.</summary>
    /// <param name="logger">The logger the warning goes to.</param>
    /// <param name="time">The clock.</param>
    public AzureMonitorExporterDiagnostics(ILogger<AzureMonitorExporterDiagnostics> logger, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(time);

        EventSource[] pending;
        lock (_gate)
        {
            _throttle = new WarningThrottle(time, Interval);
            _logger = logger;
            pending = [.. _pending];
            _pending.Clear();
        }

        foreach (var source in pending)
        {
            Enable(source);
        }
    }

    /// <summary>True for Critical, Error and Warning events.</summary>
    /// <param name="level">The level of the event.</param>
    /// <returns>Whether the event is reported.</returns>
    internal static bool IsReportable(EventLevel level) => level is EventLevel.Critical or EventLevel.Error or EventLevel.Warning;

    /// <summary>Handles one event: writes the throttled warning with the id and name only.</summary>
    /// <param name="level">The level of the event.</param>
    /// <param name="eventId">The numeric event id.</param>
    /// <param name="eventName">The event name (may be null).</param>
    /// <returns>True when a warning was written.</returns>
    internal bool Handle(EventLevel level, int eventId, string? eventName)
    {
        var logger = _logger;
        var throttle = _throttle;
        if (logger is null || throttle is null || !IsReportable(level) || !throttle.TryEnter())
        {
            return false;
        }

        LogProblem(logger, eventId, eventName);
        return true;
    }

    /// <inheritdoc />
    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        if (eventSource.Name != EventSourceName)
        {
            return;
        }

        lock (_gate)
        {
            if (_logger is null)
            {
                _pending.Add(eventSource);
                return;
            }
        }

        Enable(eventSource);
    }

    /// <inheritdoc />
    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        ArgumentNullException.ThrowIfNull(eventData);

        if (eventData.EventSource.Name == EventSourceName)
        {
            Handle(eventData.Level, eventData.EventId, eventData.EventName);
        }
    }

    [LoggerMessage(EventId = 10, Level = LogLevel.Warning, Message = "Azure Monitor exporter reported a problem (EventId {ExporterEventId}, {ExporterEventName})")]
    private static partial void LogProblem(ILogger logger, int exporterEventId, string? exporterEventName);

    private void Enable(EventSource source) => EnableEvents(source, EventLevel.Warning, EventKeywords.All);
}
