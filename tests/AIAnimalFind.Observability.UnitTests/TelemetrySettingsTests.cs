using AIAnimalFind.Observability;
using Microsoft.Extensions.Configuration;

namespace AIAnimalFind.Observability.UnitTests;

public sealed class TelemetrySettingsTests
{
    private const string Good = "InstrumentationKey=11111111-2222-3333-4444-555555555555;IngestionEndpoint=https://example.in.applicationinsights.azure.com/;LiveEndpoint=https://example.livediagnostics.monitor.azure.com/";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [Trait("AC", "FEAT-021/US-4/S4")]
    public void A_missing_or_blank_connection_string_is_Missing(string? value) =>
        Settings((TelemetrySettings.ConnectionStringKey, value)).AzureMonitor.State.ShouldBe(AzureMonitorState.Missing);

    [Theory]
    [InlineData("garbage")]
    [InlineData("InstrumentationKey=not-a-guid;IngestionEndpoint=https://x.example/")]
    [InlineData("InstrumentationKey=11111111-2222-3333-4444-555555555555;IngestionEndpoint=http://x.example/")]
    [InlineData("InstrumentationKey=11111111-2222-3333-4444-555555555555;IngestionEndpoint=/relative")]
    [InlineData("InstrumentationKey=11111111-2222-3333-4444-555555555555")]
    [InlineData("IngestionEndpoint=https://x.example/")]
    [Trait("AC", "FEAT-021/US-4/S4")]
    public void A_malformed_connection_string_is_Malformed(string value)
    {
        var setting = Settings((TelemetrySettings.ConnectionStringKey, value)).AzureMonitor;

        setting.State.ShouldBe(AzureMonitorState.Malformed);
        setting.ConnectionString.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-4/S1")]
    public void A_good_connection_string_is_Ok_with_its_endpoint()
    {
        var setting = Settings((TelemetrySettings.ConnectionStringKey, Good)).AzureMonitor;

        setting.IsOk.ShouldBeTrue();
        setting.ConnectionString.ShouldBe(Good);
        setting.Endpoint!.Host.ShouldBe("example.in.applicationinsights.azure.com");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-4/S4")]
    public void ToString_never_contains_the_connection_string_or_its_parts()
    {
        var settings = Settings((TelemetrySettings.ConnectionStringKey, Good));

        foreach (var text in new[] { settings.ToString(), settings.AzureMonitor.ToString() })
        {
            text.ShouldNotContain("11111111");
            text.ShouldNotContain("example.in");
            text.ShouldNotContain("InstrumentationKey");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-5/S2")]
    public void Sampling_defaults_apply_when_nothing_is_set()
    {
        var settings = Settings();

        settings.SamplingRatio.ShouldBe(1.0);
        settings.MaxTracesPerSecond.ShouldBe(1.0);
        settings.InvalidSettings.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("abc")]
    [InlineData("NaN")]
    [Trait("AC", "FEAT-021/US-6/S2")]
    public void An_invalid_ratio_falls_back_to_the_default_and_is_reported_by_key(string value)
    {
        var settings = Settings((TelemetrySettings.SamplingRatioKey, value));

        settings.SamplingRatio.ShouldBe(1.0);
        settings.InvalidSettings.ShouldBe([TelemetrySettings.SamplingRatioKey]);
    }

    [Theory]
    [InlineData("0.5", 0.5)]
    [InlineData("1", 1.0)]
    [InlineData("0.01", 0.01)]
    public void A_valid_ratio_is_used(string value, double expected) =>
        Settings((TelemetrySettings.SamplingRatioKey, value)).SamplingRatio.ShouldBe(expected);

    [Theory]
    [InlineData("0.05")]
    [InlineData("101")]
    [InlineData("-3")]
    [InlineData("x")]
    [Trait("AC", "FEAT-021/US-6/S2")]
    public void An_out_of_range_rate_falls_back_to_the_default_and_is_reported_by_key(string value)
    {
        var settings = Settings((TelemetrySettings.MaxTracesPerSecondKey, value));

        settings.MaxTracesPerSecond.ShouldBe(1.0);
        settings.InvalidSettings.ShouldBe([TelemetrySettings.MaxTracesPerSecondKey]);
    }

    [Theory]
    [InlineData("0.1", 0.1)]
    [InlineData("100", 100.0)]
    [InlineData("2.5", 2.5)]
    public void A_valid_rate_is_used(string value, double expected) =>
        Settings((TelemetrySettings.MaxTracesPerSecondKey, value)).MaxTracesPerSecond.ShouldBe(expected);

    [Fact]
    public void Otlp_and_console_flags_behave_as_before()
    {
        var settings = Settings((TelemetrySettings.OtlpEndpointKey, "http://localhost:4317"), (TelemetrySettings.ConsoleExporterKey, "true"));

        settings.OtlpExporter.ShouldBeTrue();
        settings.ConsoleExporter.ShouldBeTrue();
        Settings().OtlpExporter.ShouldBeFalse();
    }

    private static TelemetrySettings Settings(params (string Key, string? Value)[] values) =>
        TelemetrySettings.From(new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(p => p.Key, p => p.Value)).Build());
}
