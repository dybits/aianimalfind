using System.Diagnostics;
using AIAnimalFind.Observability;
using Microsoft.Extensions.Time.Testing;
using OpenTelemetry.Trace;

namespace AIAnimalFind.Observability.UnitTests;

public sealed class RateLimitedRatioSamplerTests
{
    [Fact]
    [Trait("AC", "FEAT-021/US-5/S2")]
    public void Ratio_one_keeps_every_trace_within_the_budget()
    {
        var sampler = new RateLimitedRatioSampler(1.0, 1.0, new FakeTimeProvider());

        for (var i = 0; i < RateLimitedRatioSampler.Burst; i++)
        {
            Decide(sampler, ActivityTraceId.CreateRandom()).ShouldBe(SamplingDecision.RecordAndSample);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-5/S2")]
    public void After_the_burst_further_traces_are_dropped()
    {
        var sampler = new RateLimitedRatioSampler(1.0, 1.0, new FakeTimeProvider());

        for (var i = 0; i < RateLimitedRatioSampler.Burst; i++)
        {
            Decide(sampler, ActivityTraceId.CreateRandom());
        }

        Decide(sampler, ActivityTraceId.CreateRandom()).ShouldBe(SamplingDecision.Drop);
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-5/S2")]
    public void The_bucket_refills_at_the_configured_rate()
    {
        var clock = new FakeTimeProvider();
        var sampler = new RateLimitedRatioSampler(1.0, 2.0, clock);
        for (var i = 0; i < RateLimitedRatioSampler.Burst; i++)
        {
            Decide(sampler, ActivityTraceId.CreateRandom());
        }

        clock.Advance(TimeSpan.FromSeconds(1));

        Decide(sampler, ActivityTraceId.CreateRandom()).ShouldBe(SamplingDecision.RecordAndSample);
        Decide(sampler, ActivityTraceId.CreateRandom()).ShouldBe(SamplingDecision.RecordAndSample);
        Decide(sampler, ActivityTraceId.CreateRandom()).ShouldBe(SamplingDecision.Drop);
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-5/S2")]
    public void The_bucket_never_holds_more_than_the_burst()
    {
        var clock = new FakeTimeProvider();
        var sampler = new RateLimitedRatioSampler(1.0, 10.0, clock);
        clock.Advance(TimeSpan.FromHours(1));

        var kept = 0;
        for (var i = 0; i < 100; i++)
        {
            if (Decide(sampler, ActivityTraceId.CreateRandom()) == SamplingDecision.RecordAndSample)
            {
                kept++;
            }
        }

        kept.ShouldBe(RateLimitedRatioSampler.Burst);
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-5/S2")]
    public void The_ratio_test_is_deterministic_on_the_trace_id()
    {
        var sampler = new RateLimitedRatioSampler(0.5, 100.0, new FakeTimeProvider());
        var low = TraceId(0x0000000000000001UL);
        var high = TraceId(0xF000000000000000UL);

        Decide(sampler, low).ShouldBe(SamplingDecision.RecordAndSample);
        Decide(sampler, high).ShouldBe(SamplingDecision.Drop);
        Decide(sampler, low).ShouldBe(SamplingDecision.RecordAndSample);
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-5/S2")]
    public void A_trace_that_fails_the_ratio_test_does_not_use_a_token()
    {
        var sampler = new RateLimitedRatioSampler(0.5, 1.0, new FakeTimeProvider());
        var high = TraceId(0xF000000000000000UL);
        for (var i = 0; i < 100; i++)
        {
            Decide(sampler, high);
        }

        Decide(sampler, TraceId(1)).ShouldBe(SamplingDecision.RecordAndSample);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.5)]
    public void An_invalid_ratio_is_rejected(double ratio) =>
        Should.Throw<ArgumentOutOfRangeException>(() => new RateLimitedRatioSampler(ratio, 1, TimeProvider.System));

    [Fact]
    [Trait("AC", "FEAT-021/US-6/S2")]
    public void Parent_based_roots_and_sampled_remote_parents_follow_the_bucket()
    {
        var sampler = RateLimitedRatioSampler.ParentBased(new RateLimitedRatioSampler(1.0, 1.0, new FakeTimeProvider()));

        Decide(sampler, ActivityTraceId.CreateRandom()).ShouldBe(SamplingDecision.RecordAndSample);
        DecideWithParent(sampler, remote: true, ActivityTraceFlags.Recorded).ShouldBe(SamplingDecision.RecordAndSample);
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-6/S2")]
    public void A_sampled_remote_parent_cannot_exceed_the_bucket()
    {
        var sampler = RateLimitedRatioSampler.ParentBased(new RateLimitedRatioSampler(1.0, 1.0, new FakeTimeProvider()));
        for (var i = 0; i < RateLimitedRatioSampler.Burst; i++)
        {
            DecideWithParent(sampler, remote: true, ActivityTraceFlags.Recorded);
        }

        DecideWithParent(sampler, remote: true, ActivityTraceFlags.Recorded).ShouldBe(SamplingDecision.Drop);
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-6/S2")]
    public void An_unsampled_remote_parent_follows_the_bucket_and_local_parents_decide()
    {
        var sampler = RateLimitedRatioSampler.ParentBased(new RateLimitedRatioSampler(1.0, 1.0, new FakeTimeProvider()));

        // An unsampled flag from a caller cannot switch tracing off (L2) ...
        DecideWithParent(sampler, remote: true, ActivityTraceFlags.None).ShouldBe(SamplingDecision.RecordAndSample);
        DecideWithParent(sampler, remote: false, ActivityTraceFlags.Recorded).ShouldBe(SamplingDecision.RecordAndSample);
        DecideWithParent(sampler, remote: false, ActivityTraceFlags.None).ShouldBe(SamplingDecision.Drop);
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-6/S2")]
    public void An_unsampled_remote_parent_cannot_exceed_the_bucket()
    {
        var sampler = RateLimitedRatioSampler.ParentBased(new RateLimitedRatioSampler(1.0, 1.0, new FakeTimeProvider()));
        for (var i = 0; i < RateLimitedRatioSampler.Burst; i++)
        {
            DecideWithParent(sampler, remote: true, ActivityTraceFlags.None);
        }

        DecideWithParent(sampler, remote: true, ActivityTraceFlags.None).ShouldBe(SamplingDecision.Drop);
    }

    private static ActivityTraceId TraceId(ulong low)
    {
        var text = "0000000000000000" + low.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
        return ActivityTraceId.CreateFromString(text);
    }

    private static SamplingDecision Decide(Sampler sampler, ActivityTraceId traceId) =>
        sampler.ShouldSample(new SamplingParameters(default, traceId, "name", ActivityKind.Server)).Decision;

    private static SamplingDecision DecideWithParent(Sampler sampler, bool remote, ActivityTraceFlags flags)
    {
        var parent = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), flags, isRemote: remote);
        return sampler.ShouldSample(new SamplingParameters(parent, parent.TraceId, "name", ActivityKind.Server)).Decision;
    }
}
