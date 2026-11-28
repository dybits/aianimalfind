using System.Diagnostics;
using AIAnimalFind.Observability;
using Microsoft.AspNetCore.Http;

namespace AIAnimalFind.Observability.UnitTests;

public sealed class OutboundOnlyPropagatorTests
{
    private const string TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

    [Fact]
    [Trait("AC", "FEAT-021/US-1/S3")]
    public void Extract_returns_nothing_for_a_valid_traceparent()
    {
        var propagator = new OutboundOnlyPropagator(DistributedContextPropagator.CreateW3CPropagator());
        var headers = new Dictionary<string, string> { ["traceparent"] = TraceParent, ["tracestate"] = "a=b" };

        propagator.ExtractTraceIdAndState(headers, Getter, out var traceId, out var traceState);

        traceId.ShouldBeNull();
        traceState.ShouldBeNull();
        propagator.ExtractBaggage(headers, Getter).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-1/S3")]
    public void The_inner_propagator_would_have_accepted_the_same_header()
    {
        var inner = DistributedContextPropagator.CreateW3CPropagator();
        var headers = new Dictionary<string, string> { ["traceparent"] = TraceParent };

        inner.ExtractTraceIdAndState(headers, Getter, out var traceId, out _);

        traceId.ShouldBe(TraceParent);
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-1/S3")]
    public void Inject_still_writes_traceparent()
    {
        using var source = new ActivitySource("AIAnimalFind.Tests.Propagator");
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == source.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        using var activity = source.StartActivity("out", ActivityKind.Client)!;
        var propagator = new OutboundOnlyPropagator(DistributedContextPropagator.CreateW3CPropagator());
        var written = new Dictionary<string, string>();

        propagator.Inject(activity, written, (carrier, name, value) => ((Dictionary<string, string>)carrier!)[name] = value);

        written["traceparent"].ShouldContain(activity.TraceId.ToHexString());
        propagator.Fields.ShouldContain("traceparent");
    }

    [Theory]
    [InlineData("/health", false, false)]
    [InlineData("/alive", false, false)]
    [InlineData("/wake/status", false, false)]
    [InlineData("/_framework/blazor.web.js", true, false)]
    [InlineData("/_content/Lib/a.css", true, false)]
    [InlineData("/app.css", true, false)]
    [InlineData("/img/a.PNG", true, false)]
    [InlineData("/fonts/x.woff2", true, false)]
    [InlineData("/robots.txt", true, false)]
    [InlineData("/listings", true, true)]
    [InlineData("/photos/3fa85f64-5717-4562-b3fc-2c963f66afa6", true, true)]
    [InlineData("/", true, true)]
    [Trait("AC", "FEAT-021/US-2/S4")]
    public void Untraced_paths_depend_on_the_edge(string path, bool tracedInternal, bool tracedPublic)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;

        TelemetryExtensions.IsTraced(context, TelemetryEdge.Internal).ShouldBe(tracedInternal);
        TelemetryExtensions.IsTraced(context, TelemetryEdge.Public).ShouldBe(tracedPublic);
    }

    private static void Getter(object? carrier, string name, out string? value, out IEnumerable<string>? values)
    {
        values = null;
        value = ((Dictionary<string, string>)carrier!).GetValueOrDefault(name);
    }
}
