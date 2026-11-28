using System.Diagnostics.Tracing;
using AIAnimalFind.Observability;
using Microsoft.Extensions.Time.Testing;

namespace AIAnimalFind.Observability.UnitTests;

public sealed class WarningThrottleTests
{
    [Fact]
    [Trait("AC", "FEAT-021/US-6/S1")]
    public void The_first_call_passes_and_the_next_within_the_interval_is_suppressed()
    {
        var clock = new FakeTimeProvider();
        var throttle = new WarningThrottle(clock, TimeSpan.FromMinutes(5));

        throttle.TryEnter().ShouldBeTrue();
        clock.Advance(TimeSpan.FromMinutes(4));
        throttle.TryEnter().ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-6/S1")]
    public void After_the_interval_a_call_passes_again_and_restarts_it()
    {
        var clock = new FakeTimeProvider();
        var throttle = new WarningThrottle(clock, TimeSpan.FromMinutes(5));
        throttle.TryEnter();

        clock.Advance(TimeSpan.FromMinutes(5));
        throttle.TryEnter().ShouldBeTrue();
        clock.Advance(TimeSpan.FromMinutes(1));
        throttle.TryEnter().ShouldBeFalse();
    }

    [Fact]
    public void A_non_positive_interval_is_rejected() =>
        Should.Throw<ArgumentOutOfRangeException>(() => new WarningThrottle(TimeProvider.System, TimeSpan.Zero));
}

public sealed class AzureMonitorExporterDiagnosticsTests
{
    [Fact]
    [Trait("AC", "FEAT-021/US-6/S1")]
    public void The_first_warning_event_is_logged_with_id_and_name_only()
    {
        var log = new TelemetryStartupReportTests.CapturingLogger();
        using var diagnostics = new AzureMonitorExporterDiagnostics(log, new FakeTimeProvider());

        diagnostics.Handle(EventLevel.Error, 7, "TransmissionFailed").ShouldBeTrue();

        var entry = log.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(Microsoft.Extensions.Logging.LogLevel.Warning);
        entry.Message.ShouldBe("Azure Monitor exporter reported a problem (EventId 7, TransmissionFailed)");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-6/S3")]
    public void Further_events_within_five_minutes_are_suppressed_and_logged_again_after()
    {
        var clock = new FakeTimeProvider();
        var log = new TelemetryStartupReportTests.CapturingLogger();
        using var diagnostics = new AzureMonitorExporterDiagnostics(log, clock);

        diagnostics.Handle(EventLevel.Warning, 1, "A");
        clock.Advance(TimeSpan.FromMinutes(2));
        diagnostics.Handle(EventLevel.Warning, 2, "B").ShouldBeFalse();
        clock.Advance(TimeSpan.FromMinutes(3));
        diagnostics.Handle(EventLevel.Warning, 3, "C").ShouldBeTrue();

        log.Entries.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(EventLevel.Informational)]
    [InlineData(EventLevel.Verbose)]
    public void Informational_events_are_ignored(EventLevel level)
    {
        var log = new TelemetryStartupReportTests.CapturingLogger();
        using var diagnostics = new AzureMonitorExporterDiagnostics(log, new FakeTimeProvider());

        diagnostics.Handle(level, 1, "A").ShouldBeFalse();

        log.Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(EventLevel.Critical, true)]
    [InlineData(EventLevel.Error, true)]
    [InlineData(EventLevel.Warning, true)]
    [InlineData(EventLevel.Informational, false)]
    public void Reportable_levels_are_warning_and_worse(EventLevel level, bool expected) =>
        AzureMonitorExporterDiagnostics.IsReportable(level).ShouldBe(expected);
}
