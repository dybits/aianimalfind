using System.Diagnostics;
using AIAnimalFind.Observability;
using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using OpenTelemetry.Trace;

namespace AIAnimalFind.Observability.UnitTests;

public sealed class AddPlatformTelemetryTests
{
    private const string Good = "InstrumentationKey=11111111-2222-3333-4444-555555555555;IngestionEndpoint=https://example.in.applicationinsights.azure.com/";

    [Fact]
    [Trait("AC", "FEAT-021/US-8/S1")]
    public void Development_without_settings_builds_without_an_azure_monitor_exporter_or_credential()
    {
        var created = new List<bool>();
        using var provider = Build(TestEnvironment.Development, Configuration(), created);

        _ = provider.GetRequiredService<TracerProvider>();
        _ = provider.GetRequiredService<OpenTelemetry.Metrics.MeterProvider>();

        created.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-4/S1")]
    public void Production_with_a_good_connection_string_builds_one_credential_for_both_exporters()
    {
        var created = new List<bool>();
        using var provider = Build(TestEnvironment.Production, Configuration((TelemetrySettings.ConnectionStringKey, Good)), created);

        Should.NotThrow(() => provider.GetRequiredService<TracerProvider>());
        Should.NotThrow(() => provider.GetRequiredService<OpenTelemetry.Metrics.MeterProvider>());

        created.ShouldBe([false]);
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-4/S4")]
    public void Production_with_a_malformed_connection_string_builds_no_credential_and_keeps_running()
    {
        var created = new List<bool>();
        using var provider = Build(TestEnvironment.Production, Configuration((TelemetrySettings.ConnectionStringKey, "garbage")), created);

        Should.NotThrow(() => provider.GetRequiredService<TracerProvider>());

        created.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-8/S2")]
    public void The_otlp_endpoint_still_registers_the_otlp_exporter_without_a_credential()
    {
        var created = new List<bool>();
        using var provider = Build(TestEnvironment.Development, Configuration((TelemetrySettings.OtlpEndpointKey, "http://localhost:4317")), created);

        Should.NotThrow(() => provider.GetRequiredService<TracerProvider>());
        Should.NotThrow(() => provider.GetRequiredService<OpenTelemetry.Metrics.MeterProvider>());
        created.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-2/S4")]
    public void Telemetry_adds_no_logging_provider()
    {
        var services = new ServiceCollection().AddLogging();
        var before = services.Count(d => d.ServiceType == typeof(ILoggerProvider));

        TelemetryExtensions.AddPlatformTelemetry(
            services,
            Configuration((TelemetrySettings.ConnectionStringKey, Good)),
            TestEnvironment.Production,
            "aianimalfind-test",
            TelemetryEdge.Internal,
            _ => new StubCredential(),
            new FakeTimeProvider());

        services.Count(d => d.ServiceType == typeof(ILoggerProvider)).ShouldBe(before);
        services.Any(d => d.ImplementationType?.Name.Contains("OpenTelemetryLogger", StringComparison.Ordinal) == true).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-4/S4")]
    public void The_startup_report_and_the_exporter_diagnostics_are_hosted_services_only_when_needed()
    {
        var withAzure = new ServiceCollection().AddLogging();
        TelemetryExtensions.AddPlatformTelemetry(withAzure, Configuration((TelemetrySettings.ConnectionStringKey, Good)), TestEnvironment.Production, "x", TelemetryEdge.Internal, _ => new StubCredential(), new FakeTimeProvider());
        var without = new ServiceCollection().AddLogging();
        TelemetryExtensions.AddPlatformTelemetry(without, Configuration(), TestEnvironment.Production, "x", TelemetryEdge.Internal, _ => new StubCredential(), new FakeTimeProvider());

        // OpenTelemetry registers its own hosted service in both; the start-up report is in both, the diagnostics listener only with Azure Monitor.
        withAzure.Count(d => d.ServiceType == typeof(IHostedService)).ShouldBe(without.Count(d => d.ServiceType == typeof(IHostedService)) + 1);
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-1/S3")]
    public void The_public_edge_replaces_the_propagator_and_the_internal_edge_does_not()
    {
        var pub = new ServiceCollection().AddLogging();
        TelemetryExtensions.AddPlatformTelemetry(pub, Configuration(), TestEnvironment.Development, "x", TelemetryEdge.Public, _ => new StubCredential(), new FakeTimeProvider());
        var inner = new ServiceCollection().AddLogging();
        TelemetryExtensions.AddPlatformTelemetry(inner, Configuration(), TestEnvironment.Development, "x", TelemetryEdge.Internal, _ => new StubCredential(), new FakeTimeProvider());

        using var publicServices = pub.BuildServiceProvider();
        publicServices.GetRequiredService<DistributedContextPropagator>().ShouldBeOfType<OutboundOnlyPropagator>();
        inner.Any(d => d.ServiceType == typeof(DistributedContextPropagator)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-5/S2")]
    public void A_sampled_root_request_is_kept_and_a_burst_over_the_bucket_is_dropped()
    {
        using var provider = Build(TestEnvironment.Development, Configuration(), []);
        _ = provider.GetRequiredService<TracerProvider>();
        using var source = new ActivitySource("Microsoft.AspNetCore");

        var recorded = 0;
        for (var i = 0; i < RateLimitedRatioSampler.Burst + 20; i++)
        {
            using var activity = source.StartActivity("request", ActivityKind.Server);
            if (activity?.Recorded == true)
            {
                recorded++;
            }
        }

        recorded.ShouldBeInRange(RateLimitedRatioSampler.Burst, RateLimitedRatioSampler.Burst + 5);
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-1/S3")]
    public void The_public_edge_sets_an_opentelemetry_propagator_that_extracts_nothing_but_still_injects()
    {
        var original = Propagators.DefaultTextMapPropagator;
        try
        {
            var carrier = new Dictionary<string, string> { ["traceparent"] = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01" };
            Register(TelemetryEdge.Public);

            var extracted = Propagators.DefaultTextMapPropagator.Extract(default, carrier, Get);
            extracted.ActivityContext.TraceId.ShouldBe(default);

            var written = new Dictionary<string, string>();
            var context = new PropagationContext(
                new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded), default);
            Propagators.DefaultTextMapPropagator.Inject(context, written, (c, k, v) => c[k] = v);
            written.ShouldContainKey("traceparent");
        }
        finally
        {
            Sdk.SetDefaultTextMapPropagator(original);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-1/S3")]
    public void The_internal_edge_leaves_the_opentelemetry_propagator_alone_so_traceparent_is_honoured()
    {
        var original = Propagators.DefaultTextMapPropagator;
        try
        {
            Sdk.SetDefaultTextMapPropagator(new CompositeTextMapPropagator([new TraceContextPropagator(), new BaggagePropagator()]));
            var carrier = new Dictionary<string, string> { ["traceparent"] = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01" };
            Register(TelemetryEdge.Internal);

            Propagators.DefaultTextMapPropagator.ShouldNotBeOfType<OutboundOnlyTextMapPropagator>();
            Propagators.DefaultTextMapPropagator.Extract(default, carrier, Get).ActivityContext.TraceId.ToHexString()
                .ShouldBe("0af7651916cd43dd8448eb211c80319c");
        }
        finally
        {
            Sdk.SetDefaultTextMapPropagator(original);
        }
    }

    private static void Register(TelemetryEdge edge) =>
        TelemetryExtensions.AddPlatformTelemetry(
            new ServiceCollection().AddLogging(),
            Configuration(),
            TestEnvironment.Development,
            "x",
            edge,
            _ => new StubCredential(),
            new FakeTimeProvider());

    private static IEnumerable<string>? Get(Dictionary<string, string> carrier, string key) =>
        carrier.TryGetValue(key, out var value) ? [value] : null;

    private static ServiceProvider Build(IHostEnvironment environment, IConfiguration configuration, List<bool> created)
    {
        var services = new ServiceCollection().AddLogging();
        TelemetryExtensions.AddPlatformTelemetry(
            services,
            configuration,
            environment,
            "aianimalfind-test",
            TelemetryEdge.Internal,
            isDevelopment =>
            {
                created.Add(isDevelopment);
                return new StubCredential();
            },
            TimeProvider.System);
        return services.BuildServiceProvider();
    }

    private static IConfiguration Configuration(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(p => p.Key, p => p.Value)).Build();

    private sealed class StubCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("no token in unit tests");

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("no token in unit tests");
    }
}
