using System.Buffers.Binary;
using System.Diagnostics;
using OpenTelemetry.Trace;

namespace AIAnimalFind.Observability;

/// <summary>
/// Decides for a new trace root: keep a share of the traces (a ratio test on the trace id, so every process agrees on the same ids) and
/// never more than a fixed number of traces per second (a token bucket with a burst), so a spike or a scan cannot flood the exporter or
/// the workspace (FEAT-021, US-5). Thread-safe, no logging, no allocation per decision beyond the result.
/// </summary>
internal sealed class RateLimitedRatioSampler : Sampler
{
    /// <summary>The burst the bucket allows before the per-second rate applies.</summary>
    public const int Burst = 30;

    private static readonly SamplingResult _keep = new(SamplingDecision.RecordAndSample);
    private static readonly SamplingResult _drop = new(SamplingDecision.Drop);

    private readonly ulong _ratioThreshold;
    private readonly double _tokensPerSecond;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private double _tokens = Burst;
    private long _lastRefill;

    /// <summary>Creates the sampler.</summary>
    /// <param name="ratio">Share of trace ids kept, 0 &lt; ratio &lt;= 1.</param>
    /// <param name="maxTracesPerSecond">Refill rate of the bucket in traces per second.</param>
    /// <param name="time">The clock (a fake one in tests).</param>
    public RateLimitedRatioSampler(double ratio, double maxTracesPerSecond, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ratio, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ratio, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxTracesPerSecond, 0);

        _ratioThreshold = ratio >= 1 ? ulong.MaxValue : (ulong)(ratio * ulong.MaxValue);
        _tokensPerSecond = maxTracesPerSecond;
        _time = time;
        _lastRefill = time.GetTimestamp();
    }

    /// <summary>
    /// Wraps a sampler for roots: a remote parent, sampled or not, follows the same bucket (it cannot raise the volume, and an unsampled flag
    /// cannot hide a caller's spans), a local parent decides for its children.
    /// </summary>
    /// <param name="root">The root sampler (this class).</param>
    /// <returns>The parent-based sampler.</returns>
    public static Sampler ParentBased(Sampler root) =>
        new ParentBasedSampler(
            root,
            remoteParentSampled: root,
            remoteParentNotSampled: root,
            localParentSampled: new AlwaysOnSampler(),
            localParentNotSampled: new AlwaysOffSampler());

    /// <inheritdoc />
    public override SamplingResult ShouldSample(in SamplingParameters samplingParameters)
    {
        if (!PassesRatio(samplingParameters.TraceId))
        {
            return _drop;
        }

        return TryTakeToken() ? _keep : _drop;
    }

    private bool PassesRatio(ActivityTraceId traceId)
    {
        if (_ratioThreshold == ulong.MaxValue)
        {
            return true;
        }

        Span<byte> bytes = stackalloc byte[16];
        traceId.CopyTo(bytes);
        return BinaryPrimitives.ReadUInt64BigEndian(bytes[8..]) < _ratioThreshold;
    }

    private bool TryTakeToken()
    {
        lock (_gate)
        {
            var now = _time.GetTimestamp();
            var elapsed = _time.GetElapsedTime(_lastRefill, now).TotalSeconds;
            _lastRefill = now;
            if (elapsed > 0)
            {
                _tokens = Math.Min(Burst, _tokens + (elapsed * _tokensPerSecond));
            }

            if (_tokens < 1)
            {
                return false;
            }

            _tokens -= 1;
            return true;
        }
    }
}
