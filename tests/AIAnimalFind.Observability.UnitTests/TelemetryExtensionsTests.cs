using System.Diagnostics;
using AIAnimalFind.Observability;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace AIAnimalFind.Observability.UnitTests;

public sealed class TelemetryExtensionsTests
{
    [Fact]
    public void Nothing_is_exported_by_default()
    {
        var settings = TelemetrySettings.From(Configuration());

        settings.OtlpExporter.ShouldBeFalse();
        settings.ConsoleExporter.ShouldBeFalse();
    }

    [Theory]
    [InlineData("http://localhost:4317", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void The_otlp_exporter_follows_the_standard_endpoint_setting(string endpoint, bool expected) =>
        TelemetrySettings.From(Configuration((TelemetrySettings.OtlpEndpointKey, endpoint))).OtlpExporter.ShouldBe(expected);

    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    [InlineData("yes", false)]
    [InlineData("", false)]
    public void The_console_exporter_is_on_only_for_true(string value, bool expected) =>
        TelemetrySettings.From(Configuration((TelemetrySettings.ConsoleExporterKey, value))).ConsoleExporter.ShouldBe(expected);

    [Theory]
    [InlineData("/health", false)]
    [InlineData("/alive", false)]
    [InlineData("/wake/status", false)]
    [InlineData("/HEALTH", false)]
    [InlineData("/", true)]
    [InlineData("/api/listings", true)]
    [InlineData("/health/extra", true)]
    [InlineData("/api/health", true)]
    public void Health_probes_are_not_traced(string path, bool expected)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;

        TelemetryExtensions.IsTraced(context).ShouldBe(expected);
    }

    [Fact]
    public void The_providers_carry_the_service_name()
    {
        using var services = new ServiceCollection()
            .AddLogging()
            .AddPlatformTelemetry(Configuration(), TestEnvironment.Development, "aianimalfind-test")
            .BuildServiceProvider();

        var tracer = services.GetRequiredService<TracerProvider>();
        var meter = services.GetRequiredService<MeterProvider>();

        ServiceName(tracer.GetResource().Attributes).ShouldBe("aianimalfind-test");
        ServiceName(meter.GetResource().Attributes).ShouldBe("aianimalfind-test");
    }

    [Fact]
    public void An_incoming_request_activity_is_sampled_so_the_trace_continues_downstream()
    {
        using var services = new ServiceCollection()
            .AddLogging()
            .AddPlatformTelemetry(Configuration(), TestEnvironment.Development, "aianimalfind-test")
            .BuildServiceProvider();
        _ = services.GetRequiredService<TracerProvider>();

        // The source ASP.NET Core uses for the activity of a request: the provider must listen to it.
        using var source = new ActivitySource("Microsoft.AspNetCore");
        using var activity = source.StartActivity("request", ActivityKind.Server);

        activity.ShouldNotBeNull();
        activity.Recorded.ShouldBeTrue();
        activity.IdFormat.ShouldBe(ActivityIdFormat.W3C);
    }

    [Fact]
    public void Both_exporters_can_be_registered_without_a_collector_running()
    {
        using var services = new ServiceCollection()
            .AddLogging()
            .AddPlatformTelemetry(
                Configuration((TelemetrySettings.OtlpEndpointKey, "http://localhost:4317"), (TelemetrySettings.ConsoleExporterKey, "true")),
                TestEnvironment.Development,
                "aianimalfind-test")
            .BuildServiceProvider();

        Should.NotThrow(() => services.GetRequiredService<TracerProvider>());
        Should.NotThrow(() => services.GetRequiredService<MeterProvider>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void A_service_name_is_required(string name) =>
        Should.Throw<ArgumentException>(() => new ServiceCollection().AddPlatformTelemetry(Configuration(), TestEnvironment.Development, name));

    private static string? ServiceName(IEnumerable<KeyValuePair<string, object>> attributes) =>
        attributes.Where(attribute => attribute.Key == "service.name").Select(attribute => attribute.Value?.ToString()).SingleOrDefault();

    private static IConfiguration Configuration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();
}
