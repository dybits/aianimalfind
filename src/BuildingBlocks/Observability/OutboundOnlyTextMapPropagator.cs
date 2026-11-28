using OpenTelemetry;
using OpenTelemetry.Context.Propagation;

namespace AIAnimalFind.Observability;

/// <summary>
/// The OpenTelemetry counterpart of <see cref="OutboundOnlyPropagator"/>: writes W3C trace context and baggage to outgoing calls as the
/// default does, but extracts nothing from incoming ones, so the instrumentation starts a new trace for a browser request.
/// </summary>
internal sealed class OutboundOnlyTextMapPropagator : TextMapPropagator
{
    private readonly TextMapPropagator _inner;

    /// <summary>Creates the propagator.</summary>
    /// <param name="inner">The propagator used for writing.</param>
    public OutboundOnlyTextMapPropagator(TextMapPropagator inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    /// <inheritdoc />
    public override ISet<string>? Fields => _inner.Fields;

    /// <summary>Creates the propagator over the SDK default (trace context + baggage).</summary>
    /// <returns>The outbound-only propagator.</returns>
    public static OutboundOnlyTextMapPropagator CreateDefault() =>
        new(new CompositeTextMapPropagator([new TraceContextPropagator(), new BaggagePropagator()]));

    /// <inheritdoc />
    public override PropagationContext Extract<T>(PropagationContext context, T carrier, Func<T, string, IEnumerable<string>?> getter) => context;

    /// <inheritdoc />
    public override void Inject<T>(PropagationContext context, T carrier, Action<T, string, string> setter) =>
        _inner.Inject(context, carrier, setter);
}
