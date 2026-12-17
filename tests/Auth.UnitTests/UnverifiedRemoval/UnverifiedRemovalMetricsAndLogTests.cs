using System.Reflection;
using System.Text.RegularExpressions;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.UnverifiedRemoval;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;

namespace Auth.UnitTests.UnverifiedRemoval;

/// <summary>The log ids and the counters of the removal (FEAT-040, 02-architecture 2.5): unique ids, no address and no account id, a fixed tag only.</summary>
public sealed partial class UnverifiedRemovalMetricsAndLogTests
{
    private static string AuthSource(params string[] parts) =>
        Path.GetFullPath(Path.Combine([AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Services", "Auth", .. parts]));

    private static IEnumerable<string> AuthFiles() =>
        Directory.EnumerateFiles(AuthSource(), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    [GeneratedRegex(@"(?:EventId\s*=\s*|Write\()(?<id>\d{4})\b")]
    private static partial Regex EventIdRegex();

    private static IEnumerable<LoggerMessageAttribute> Messages() =>
        typeof(UnverifiedRemovalLog).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Select(method => method.GetCustomAttribute<LoggerMessageAttribute>())
            .Where(attribute => attribute is not null)
            .Select(attribute => attribute!);

    [Fact]
    [Trait("AC", "FEAT-040/US-6/S1")]
    public void TheIds_Are3911To3917_Unique_AndUsedNowhereElseInAuth()
    {
        var ids = Messages().Select(message => message.EventId).Order().ToList();

        ids.ShouldBe([3911, 3912, 3913, 3914, 3915, 3916, 3917]);

        var elsewhere = AuthFiles()
            .Where(path => !path.EndsWith("UnverifiedRemovalLog.cs", StringComparison.Ordinal))
            .SelectMany(path => EventIdRegex().Matches(File.ReadAllText(path)).Select(match => int.Parse(match.Groups["id"].Value, System.Globalization.CultureInfo.InvariantCulture)))
            .Where(id => id is >= 3911 and <= 3917)
            .ToList();
        elsewhere.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-6/S1")]
    public void NoTemplate_HasAnAddressOrAnAccountIdPlaceholder()
    {
        foreach (var message in Messages())
        {
            var placeholders = Regex.Matches(message.Message ?? string.Empty, @"\{(?<name>\w+)\}").Select(match => match.Groups["name"].Value).ToList();

            placeholders.ShouldNotContain(name => name.Contains("Email", StringComparison.OrdinalIgnoreCase), message.Message);
            placeholders.ShouldNotContain(name => name.Contains("UserId", StringComparison.OrdinalIgnoreCase), message.Message);
            placeholders.ShouldNotContain(name => name.Contains("Id", StringComparison.Ordinal) && name != "DurationMs", message.Message);
            placeholders.ShouldNotContain(name => name.Contains("Token", StringComparison.OrdinalIgnoreCase), message.Message);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-6/S1")]
    public void TheMethods_TakeNoGuidAndNoString_ExceptFixedCodesAndExceptionTypeNames()
    {
        var methods = typeof(UnverifiedRemovalLog).GetMethods(BindingFlags.Public | BindingFlags.Static);

        methods.SelectMany(method => method.GetParameters()).ShouldNotContain(parameter => parameter.ParameterType == typeof(Guid));
        methods.SelectMany(method => method.GetParameters()).Where(parameter => parameter.ParameterType == typeof(string)).Select(parameter => parameter.Name)
            .Distinct().Order().ShouldBe(["exceptionType", "reason", "stage"]);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-6/S1")]
    public void TheErrors_AreAtErrorLevel()
    {
        Messages().Single(message => message.EventId == 3912).Level.ShouldBe(LogLevel.Error);
        Messages().Single(message => message.EventId == 3913).Level.ShouldBe(LogLevel.Error);
        Messages().Single(message => message.EventId == 3917).Level.ShouldBe(LogLevel.Error);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-6/S1")]
    public void TheCounters_AreOnTheAuthMeter_AndCarryOnlyAFixedReasonTag()
    {
        using var audit = new AuditHarness();
        var metrics = new UnverifiedRemovalMetrics(audit.MeterFactory);
        var removed = audit.Collect("auth.unverified_removal.removed");
        var kept = audit.Collect("auth.unverified_removal.kept");
        var failed = audit.Collect("auth.unverified_removal.failed");

        metrics.Removed();
        metrics.Kept(UnverifiedRemovalMetrics.Listing);
        metrics.Kept(UnverifiedRemovalMetrics.ContactRequest);
        metrics.Kept(UnverifiedRemovalMetrics.VerifiedInMain);
        metrics.Kept(UnverifiedRemovalMetrics.Changed);
        metrics.Kept(UnverifiedRemovalMetrics.FreshLink);
        metrics.Failed();

        removed.GetMeasurementSnapshot().Single().Value.ShouldBe(1);
        failed.GetMeasurementSnapshot().Single().Value.ShouldBe(1);
        kept.GetMeasurementSnapshot().Select(measurement => measurement.Tags.Single().Key).Distinct().ShouldBe(["reason"]);
        kept.GetMeasurementSnapshot().Select(measurement => (string)measurement.Tags["reason"]!)
            .ShouldBe(["listing", "contact_request", "verified_in_main", "changed", "fresh_link"]);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-6/S1")]
    public void TheDueGauge_IsReadable()
    {
        using var audit = new AuditHarness();
        var metrics = new UnverifiedRemovalMetrics(audit.MeterFactory);
        using var gauge = new Microsoft.Extensions.Diagnostics.Metrics.Testing.MetricCollector<int>(audit.MeterFactory, AuthMetrics.MeterName, "auth.unverified_removal.due");

        metrics.SetDue(7);
        gauge.RecordObservableInstruments();

        gauge.LastMeasurement!.Value.ShouldBe(7);
    }
}
