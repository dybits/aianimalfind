using System.Diagnostics;

namespace AIAnimalFind.Observability;

/// <summary>
/// A propagator that writes trace context to outgoing calls (so the trace continues to the gateway and on) but never reads it from
/// incoming ones, so a browser cannot pick the trace id or set the sampled flag of a request that reaches the public site.
/// </summary>
internal sealed class OutboundOnlyPropagator : DistributedContextPropagator
{
    private readonly DistributedContextPropagator _inner;

    /// <summary>Creates the propagator.</summary>
    /// <param name="inner">The propagator used for writing (W3C).</param>
    public OutboundOnlyPropagator(DistributedContextPropagator inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    /// <inheritdoc />
    public override IReadOnlyCollection<string> Fields => _inner.Fields;

    /// <inheritdoc />
    public override void Inject(Activity? activity, object? carrier, PropagatorSetterCallback? setter) =>
        _inner.Inject(activity, carrier, setter);

    /// <inheritdoc />
    public override void ExtractTraceIdAndState(object? carrier, PropagatorGetterCallback? getter, out string? traceId, out string? traceState)
    {
        traceId = null;
        traceState = null;
    }

    /// <inheritdoc />
    public override IEnumerable<KeyValuePair<string, string?>>? ExtractBaggage(object? carrier, PropagatorGetterCallback? getter) => null;
}
