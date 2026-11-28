namespace AIAnimalFind.Observability;

/// <summary>Where a process sits relative to the internet; decides whether it trusts inbound trace context and which paths it traces.</summary>
public enum TelemetryEdge
{
    /// <summary>Behind another platform service (gateway, Auth, Main): honours an incoming <c>traceparent</c>.</summary>
    Internal = 0,

    /// <summary>
    /// Faces browsers (Web): ignores an incoming <c>traceparent</c> (a browser must not choose the trace id or force sampling) and does not
    /// trace framework or static-asset requests.
    /// </summary>
    Public = 1,
}
