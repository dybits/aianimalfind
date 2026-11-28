using System.Diagnostics;
using Azure.Core;
using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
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
/// set (the exporter reads the standard <c>OTEL_EXPORTER_OTLP_*</c> settings itself), spans are written to the console when
/// <c>Telemetry:ConsoleExporter</c> is <c>true</c> (a local check without a collector), and spans and a short list of metrics go to
/// Application Insights when <c>APPLICATIONINSIGHTS_CONNECTION_STRING</c> is a well-formed connection string (FEAT-021, ADR-0030
/// amendment 1; Entra token only, no log export). A privacy processor scrubs every span before any exporter sees it.
/// </para>
/// </summary>
public static class TelemetryExtensions
{
    /// <summary>The prefix of the meters of the platform (<c>AIAnimalFind.Auth</c>, <c>AIAnimalFind.Main</c>, ...).</summary>
    public const string MeterPattern = "AIAnimalFind.*";

    /// <summary>The paths that are never traced: liveness and readiness probes and the three-state wake status poll of the cold-start page (FEAT-019, cost).</summary>
    internal static readonly string[] UntracedPaths = ["/health", "/alive", "/wake/status"];

    private static readonly string[] _staticAssetExtensions =
    [
        ".css", ".js", ".mjs", ".map", ".png", ".jpg", ".jpeg", ".gif", ".svg", ".ico", ".webp", ".woff", ".woff2", ".txt",
    ];

    /// <summary>Registers tracing and metrics for the process named <paramref name="serviceName"/> (for example <c>aianimalfind-main</c>).</summary>
    /// <param name="services">The service collection of the host.</param>
    /// <param name="configuration">The configuration of the host; see <see cref="TelemetrySettings"/> for the keys read.</param>
    /// <param name="environment">The host environment (Development uses the Azure CLI credential and stays silent about a missing connection string).</param>
    /// <param name="serviceName">The <c>service.name</c> every span and metric of this process carries.</param>
    /// <param name="edge">Whether the process faces the internet (Web) or sits behind the platform.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddPlatformTelemetry(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment,
        string serviceName,
        TelemetryEdge edge = TelemetryEdge.Internal) =>
        AddPlatformTelemetry(services, configuration, environment, serviceName, edge, TelemetryCredentialFactory.Create, TimeProvider.System);

    /// <summary>The same registration with the credential and the clock replaced (unit tests).</summary>
    internal static IServiceCollection AddPlatformTelemetry(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment,
        string serviceName,
        TelemetryEdge edge,
        Func<bool, TokenCredential> credentialFactory,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        var settings = TelemetrySettings.From(configuration);
        var isDevelopment = environment.IsDevelopment();
        var azureMonitor = settings.AzureMonitor.IsOk;
        var localDiagnosis = settings.OtlpExporter || settings.ConsoleExporter;

        // One credential for both exporters, built only when the Azure Monitor path is on (no lookup locally).
        var credential = new Lazy<TokenCredential>(() => credentialFactory(isDevelopment));

        void ConfigureExporter(AzureMonitorExporterOptions options)
        {
            options.ConnectionString = settings.AzureMonitor.ConnectionString;
            options.Credential = credential.Value;
            options.DisableOfflineStorage = true;
        }

        services.AddSingleton(settings);
        services.AddHostedService(sp => new TelemetryStartupReport(settings, isDevelopment, sp.GetRequiredService<ILogger<TelemetryStartupReport>>()));

        if (azureMonitor)
        {
            services.AddHostedService(sp => new ExporterDiagnosticsLifetime(
                new AzureMonitorExporterDiagnostics(sp.GetRequiredService<ILogger<AzureMonitorExporterDiagnostics>>(), time)));
        }

        if (edge == TelemetryEdge.Public)
        {
            services.Replace(ServiceDescriptor.Singleton<DistributedContextPropagator>(
                new OutboundOnlyPropagator(DistributedContextPropagator.CreateW3CPropagator())));

            // The OpenTelemetry ASP.NET Core instrumentation extracts with its own default text-map propagator, not the runtime one above,
            // and would re-parent the span to a browser's traceparent (QA D1). Process-wide setting, Web edge only.
            Sdk.SetDefaultTextMapPropagator(OutboundOnlyTextMapPropagator.CreateDefault());
        }

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName, serviceVersion: ServiceVersion()))
            .WithTracing(tracing =>
            {
                tracing
                    .SetSampler(RateLimitedRatioSampler.ParentBased(new RateLimitedRatioSampler(settings.SamplingRatio, settings.MaxTracesPerSecond, time)))
                    .AddAspNetCoreInstrumentation(options =>
                    {
                        options.Filter = context => IsTraced(context, edge);

                        // The event of a failed request carries type and stack trace only: the message can hold what the user typed, and
                        // a finished span's events cannot be edited by the privacy processor (see TelemetryPrivacyProcessor).
                        options.RecordException = false;
                        options.EnrichWithException = (activity, exception) => ExceptionEvent.Record(activity, exception);
                    })
                    .AddHttpClientInstrumentation()
                    .AddSqlClientInstrumentation()
                    .AddProcessor(new TelemetryPrivacyProcessor());

                if (azureMonitor)
                {
                    tracing.AddAzureMonitorTraceExporter(ConfigureExporter);
                }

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
                    .AddMeter(MeterPattern);

                if (localDiagnosis)
                {
                    metrics.AddRuntimeInstrumentation();
                }

                if (azureMonitor)
                {
                    metrics.AddView(instrument => AzureMonitorMetricAllowList.IsAllowed(instrument) ? null : MetricStreamConfiguration.Drop);
                    metrics.AddAzureMonitorMetricExporter(ConfigureExporter);
                }

                if (settings.OtlpExporter)
                {
                    metrics.AddOtlpExporter();
                }
            });

        return services;
    }

    /// <summary>True for every request except the health probes (they would drown the real traces).</summary>
    internal static bool IsTraced(HttpContext context) => IsTraced(context, TelemetryEdge.Internal);

    /// <summary>
    /// True for every request except the health probes; on the public edge also the Blazor framework files, the component static assets
    /// and requests for a static file by extension (they are not user actions and would multiply the volume).
    /// </summary>
    internal static bool IsTraced(HttpContext context, TelemetryEdge edge)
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

        if (edge == TelemetryEdge.Public)
        {
            if (path.StartsWithSegments("/_framework", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/_content", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var value = path.Value ?? string.Empty;
            var lastSegment = value[(value.LastIndexOf('/') + 1)..];
            var dot = lastSegment.LastIndexOf('.');
            if (dot >= 0 && Array.Exists(_staticAssetExtensions, e => lastSegment.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
        }

        return true;
    }

    private static string? ServiceVersion() =>
        System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString();

    /// <summary>Keeps the exporter diagnostics listener alive for the life of the host and disposes it with it.</summary>
    private sealed class ExporterDiagnosticsLifetime(AzureMonitorExporterDiagnostics diagnostics) : IHostedService, IDisposable
    {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Dispose() => diagnostics.Dispose();
    }
}
