using System.Diagnostics.Metrics;
using System.Reflection;
using Main.Application.Observability;
using Microsoft.Extensions.Logging;

namespace Main.UnitTests.Retention;

/// <summary>Logs and metrics of the purge and retention work (FEAT-028, NFR Observability and Privacy): ids, counts, enums and exception types only; the documented names exist.</summary>
public sealed class RetentionObservabilityTests
{
    private static readonly int[] _eventIds = [8838, 8840, 8841, 8842, 8843, 8844, 8845, 8846, 8847, 8848, 8849, 8850, 8851, 8852, 8853];

    private static List<(MethodInfo Method, LoggerMessageAttribute Attribute)> Methods() =>
        [.. typeof(MainLog).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .SelectMany(method => method.GetCustomAttributes<LoggerMessageAttribute>().Select(attribute => (method, attribute)))
            .Where(pair => _eventIds.Contains(pair.attribute.EventId))];

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Privacy")]
    public void EveryEventOfTheFeature_Exists_WithAUniqueId()
    {
        Methods().Select(pair => pair.Attribute.EventId).Order().ShouldBe(_eventIds.Order());
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Privacy")]
    public void TheLogMethods_TakeOnlyIdsCountsEnumsAndExceptionTypes_NeverATitleATextAnAddressOrACoordinate()
    {
        foreach (var (method, _) in Methods())
        {
            foreach (var parameter in method.GetParameters().Skip(1))
            {
                var name = parameter.Name!.ToLowerInvariant();
                var type = parameter.ParameterType;
                var allowedType = type == typeof(Guid) || type == typeof(int) || type == typeof(long) || type == typeof(double) || type.IsEnum
                    || (type == typeof(string) && name is "exceptiontype" or "code");
                allowedType.ShouldBeTrue($"{method.Name}.{parameter.Name} must be an id, a count, an enum or the exception type");
                foreach (var forbidden in new[] { "title", "text", "email", "address", "comment", "phone", "latitude", "longitude", "description", "message", "area", "name" })
                {
                    name.ShouldNotContain(forbidden, customMessage: method.Name);
                }
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Observability")]
    public void TheMetrics_HaveTheDocumentedNames()
    {
        var names = new List<string>();
        using var meters = new Main.UnitTests.TestSupport.TestMeterFactory();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, _) => names.Add(instrument.Name),
        };
        listener.Start();

        _ = new MainMetrics(meters);

        names.ShouldContain("main.listings.purged");
        names.ShouldContain("main.listings.purge_failed");
        names.ShouldContain("main.listings.purge_pending");
        names.ShouldContain("main.listings.purge_oldest_age");
        names.ShouldContain("main.listings.refused_unverified");
        names.ShouldContain("main.purge.tombstones_written");
        names.ShouldContain("main.retention.due");
        names.ShouldContain("main.retention.overdue_oldest_age");
        names.ShouldContain("main.retention.warnings_queued");
        names.ShouldContain("main.retention.notices");
        names.ShouldContain("main.retention.deleted");
    }
}
