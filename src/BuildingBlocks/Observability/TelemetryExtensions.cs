using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace AIAnimalFind.Observability;

/// <summary>
/// Distributed tracing and metrics for one process of the platform, the same way in every process (ADR-0004: shared set-up that is
/// duplicated lives in a small building block, not in Aspire ServiceDefaults).
/// <para>
/// A request keeps one W3C trace id on its whole way: Web, the API gateway, Auth or Main, and the database call. The id is the
/// <c>TraceId</c> of every JSON log line (the logging scopes) and the <c>traceId</c> of every ProblemDetails answer, so a line of one
/// service can be matched with the lines of the others. Health probes are not traced.
/// </para>
/// <para>
/// Nothing is exported unless it is asked for: spans and metrics go to an OTLP collector when <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is
/// set (the exporter reads the standard <c>OTEL_EXPORTER_OTLP_*</c> settings itself), and spans are written to the console when
/// <c>Telemetry:ConsoleExporter</c> is <c>true</c> (a local check without a collector).
/// </para>
/// </summary>
public static class TelemetryExtensions
{
    /// <summary>The prefix of the meters of the platform (<c>AIAnimalFind.Auth</c>, <c>AIAnimalFind.Main</c>, ...).</summary>
    public const string MeterPattern = "AIAnimalFind.*";

    /// <summary>The paths that are never traced: liveness and readiness probes and the three-state wake status poll of the cold-start page (FEAT-019, cost).</summary>
    internal static readonly string[] UntracedPaths = ["/health", "/alive", "/wake/status"];

    /// <summary>Registers tracing and metrics for the process named <paramref name="serviceName"/> (for example <c>aianimalfind-main</c>).</summary>
    /// <param name="services">The service collection of the host.</param>
    /// <param name="configuration">The configuration of the host; see <see cref="TelemetrySettings"/> for the keys read.</param>
    /// <param name="serviceName">The <c>service.name</c> every span and metric of this process carries.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddPlatformTelemetry(this IServiceCollection services, IConfiguration configuration, string serviceName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        var settings = TelemetrySettings.From(configuration);

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName, serviceVersion: ServiceVersion()))
            .WithTracing(tracing =>
            {
                tracing
                    .AddAspNetCoreInstrumentation(options => options.Filter = IsTraced)
                    .AddHttpClientInstrumentation()
                    .AddSqlClientInstrumentation();

                if (settings.OtlpExporter)
                {
                    tracing.AddOtlpExporter();
                }

                if (settings.ConsoleExporter)
                {
                    tracing.AddConsoleExporter();
                }
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter(MeterPattern);

                if (settings.OtlpExporter)
                {
                    metrics.AddOtlpExporter();
                }
            });

        return services;
    }

    /// <summary>True for every request except the health probes (they would drown the real traces).</summary>
    internal static bool IsTraced(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var path = context.Request.Path;
        foreach (var untraced in UntracedPaths)
        {
            if (path.Equals(untraced, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static string? ServiceVersion() =>
        System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString();
}

/// <summary>What the configuration asks of the telemetry. Contains no secret.</summary>
/// <param name="OtlpExporter">Spans and metrics are sent to an OTLP collector.</param>
/// <param name="ConsoleExporter">Spans are written to the console.</param>
public sealed record TelemetrySettings(bool OtlpExporter, bool ConsoleExporter)
{
    /// <summary>The standard OpenTelemetry setting that names the collector; its presence turns the OTLP exporter on.</summary>
    public const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>The key that turns the console exporter on (<c>true</c>/<c>false</c>).</summary>
    public const string ConsoleExporterKey = "Telemetry:ConsoleExporter";

    /// <summary>Reads the settings. Nothing is exported by default.</summary>
    /// <param name="configuration">The configuration of the host.</param>
    /// <returns>The settings.</returns>
    public static TelemetrySettings From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        return new TelemetrySettings(
            OtlpExporter: !string.IsNullOrWhiteSpace(configuration[OtlpEndpointKey]),
            ConsoleExporter: bool.TryParse(configuration[ConsoleExporterKey], out var console) && console);
    }
}
