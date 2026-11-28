using AIAnimalFind.Observability;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace AIAnimalFind.Observability.UnitTests;

public sealed class TelemetryStartupReportTests
{
    private const string Good = "InstrumentationKey=11111111-2222-3333-4444-555555555555;IngestionEndpoint=https://example.in.applicationinsights.azure.com/";

    [Fact]
    [Trait("AC", "FEAT-021/US-8/S1")]
    public async Task Development_with_no_setting_logs_nothing()
    {
        var log = await Run(isDevelopment: true, (TelemetrySettings.ConnectionStringKey, null));

        log.Entries.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-4/S4")]
    public async Task Production_with_a_missing_setting_logs_exactly_one_warning_naming_only_the_key()
    {
        var log = await Run(isDevelopment: false, (TelemetrySettings.ConnectionStringKey, null));

        var entry = log.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Message.ShouldBe("Telemetry export disabled: APPLICATIONINSIGHTS_CONNECTION_STRING is missing");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-4/S4")]
    public async Task A_malformed_setting_logs_one_warning_without_the_value()
    {
        var log = await Run(isDevelopment: false, (TelemetrySettings.ConnectionStringKey, "InstrumentationKey=secret-ish-value"));

        var entry = log.Entries.ShouldHaveSingleItem();
        entry.Message.ShouldBe("Telemetry export disabled: APPLICATIONINSIGHTS_CONNECTION_STRING is malformed");
        entry.Message.ShouldNotContain("secret-ish-value");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-4/S1")]
    public async Task A_valid_setting_logs_nothing_and_never_the_value()
    {
        var log = await Run(isDevelopment: false, (TelemetrySettings.ConnectionStringKey, Good));

        log.Entries.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-6/S2")]
    public async Task An_invalid_sampling_setting_logs_one_warning_naming_only_the_key()
    {
        var log = await Run(isDevelopment: false, (TelemetrySettings.ConnectionStringKey, Good), (TelemetrySettings.SamplingRatioKey, "7"));

        var entry = log.Entries.ShouldHaveSingleItem();
        entry.Message.ShouldBe("Telemetry setting Telemetry:SamplingRatio is out of range, the default is used");
        entry.Message.ShouldNotContain("7");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-6/S2")]
    public async Task Development_stays_silent_for_an_invalid_sampling_setting()
    {
        var log = await Run(isDevelopment: true, (TelemetrySettings.SamplingRatioKey, "7"));

        log.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_report_never_throws_and_stop_completes()
    {
        var report = new TelemetryStartupReport(TelemetrySettings.From(Configuration()), false, new ThrowingLogger());

        await Should.NotThrowAsync(() => report.StartAsync(CancellationToken.None));
        await Should.NotThrowAsync(() => report.StopAsync(CancellationToken.None));
    }

    private static async Task<CapturingLogger> Run(bool isDevelopment, params (string Key, string? Value)[] values)
    {
        var log = new CapturingLogger();
        var report = new TelemetryStartupReport(TelemetrySettings.From(Configuration(values)), isDevelopment, log);
        await report.StartAsync(CancellationToken.None);
        return log;
    }

    private static IConfiguration Configuration(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(p => p.Key, p => p.Value)).Build();

    internal sealed class CapturingLogger : ILogger<TelemetryStartupReport>, ILogger<AzureMonitorExporterDiagnostics>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class ThrowingLogger : ILogger<TelemetryStartupReport>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            throw new InvalidOperationException("logger down");
    }
}
