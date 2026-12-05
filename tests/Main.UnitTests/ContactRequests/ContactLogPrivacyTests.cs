using System.Reflection;
using System.Text.RegularExpressions;
using Main.Application.Observability;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;

namespace Main.UnitTests.ContactRequests;

/// <summary>
/// The logs and metrics of FEAT-011 (T21, NFR observability and privacy): the new log events (8811-8830) carry ids, counts and codes only,
/// never an address, a listing title or a body; the metric tags are codes.
/// </summary>
public sealed partial class ContactLogPrivacyTests : IDisposable
{
    private readonly TestMeterFactory _meters = new();

    public void Dispose() => _meters.Dispose();

    private static List<(MethodInfo Method, LoggerMessageAttribute Attribute)> ContactEvents() =>
    [
        .. typeof(MainLog).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .SelectMany(method => method.GetCustomAttributes<LoggerMessageAttribute>().Select(attribute => (method, attribute)))
            .Where(pair => pair.attribute.EventId is >= 8811 and <= 8830),
    ];

    [GeneratedRegex(@"\{(?<name>[A-Za-z]+)\}")]
    private static partial Regex Placeholder();

    [Fact]
    [Trait("AC", "FEAT-011/NFR-privacy")]
    public void TheContactLogEvents_ExistInTheReservedRange_WithUniqueIds()
    {
        var events = ContactEvents();

        events.Count.ShouldBeGreaterThanOrEqualTo(8);
        events.Select(pair => pair.Attribute.EventId).Distinct().Count().ShouldBe(events.Count);
        events.Select(pair => pair.Attribute.EventId).ShouldAllBe(id => id >= 8811 && id <= 8830);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-privacy")]
    public void NoContactLogTemplate_HasAPlaceholderForAnAddressATitleABodyOrAName()
    {
        foreach (var (method, attribute) in ContactEvents())
        {
            var placeholders = Placeholder().Matches(attribute.Message!).Select(match => match.Groups["name"].Value.ToLowerInvariant()).ToList();
            placeholders.ShouldNotBeEmpty(method.Name);

            foreach (var name in placeholders)
            {
                foreach (var forbidden in new[] { "email", "address", "title", "body", "text", "name", "phone", "comment", "description", "token", "location" })
                {
                    name.Contains(forbidden, StringComparison.Ordinal).ShouldBeFalse($"{method.Name}: placeholder {name}");
                }
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-privacy")]
    public void TheContactLogMethods_TakeOnlyIdsCountsCodesAndEnums()
    {
        var allowed = new[] { typeof(Guid), typeof(int), typeof(long), typeof(string), typeof(ILogger) };

        foreach (var (method, _) in ContactEvents())
        {
            foreach (var parameter in method.GetParameters())
            {
                (allowed.Contains(parameter.ParameterType) || parameter.ParameterType.IsEnum).ShouldBeTrue($"{method.Name}.{parameter.Name}");

                if (parameter.ParameterType == typeof(string))
                {
                    // A string is a code or a type name, nothing a person typed.
                    parameter.Name.ShouldBeOneOf("code", "exceptionType", "action"); // action: create or accept (FEAT-013)
                }
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-privacy")]
    public void TheContactLogSource_NeverMentionsAnAddressOrATitleInTheTemplates()
    {
        var source = File.ReadAllText(Path.Combine(SourceTree.MainService, "Main.Application", "Observability", "MainLog.cs"));
        var start = source.IndexOf("EventId = 8811", StringComparison.Ordinal);
        start.ShouldBeGreaterThan(0);

        var contactPart = source[start..];
        foreach (Match match in Regex.Matches(contactPart, "Message = \"(?<text>[^\"]*)\""))
        {
            var template = match.Groups["text"].Value;
            foreach (Match placeholder in Placeholder().Matches(template))
            {
                placeholder.Groups["name"].Value.ToLowerInvariant().ShouldNotContain("email");
                placeholder.Groups["name"].Value.ToLowerInvariant().ShouldNotContain("title");
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-observability")]
    public void TheMetrics_AreCounters_TaggedByCodes()
    {
        var metrics = new MainMetrics(_meters);
        using var created = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.contact_requests.created");
        using var cancelled = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.contact_requests.cancelled");
        using var refused = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.contact_requests.refused");

        metrics.ContactRequestCreated("listing");
        metrics.ContactRequestCancelled("TargetUnavailable", 3);
        metrics.ContactRequestRefused("contact-cooldown");

        created.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["origin"].ShouldBe("listing");
        var cancel = cancelled.GetMeasurementSnapshot().ShouldHaveSingleItem();
        (cancel.Value, cancel.Tags["reason"]).ShouldBe((3L, "TargetUnavailable"));
        refused.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["code"].ShouldBe("contact-cooldown");
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-observability")]
    public void ThePr3LogEvents_8819To8823_Exist_AndStayInsideTheReservedRange()
    {
        var ids = ContactEvents().Select(pair => pair.Attribute.EventId).ToHashSet();

        ids.ShouldBeSubsetOf(Enumerable.Range(8811, 20));
        ids.ShouldContain(8819);
        ids.ShouldContain(8820);
        ids.ShouldContain(8821);
        ids.ShouldContain(8822);
        ids.ShouldContain(8823);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-observability")]
    public void TheAnswerAndExpiryMetrics_AreUntaggedCounters()
    {
        var metrics = new MainMetrics(_meters);
        using var accepted = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.contact_requests.accepted");
        using var declined = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.contact_requests.declined");
        using var expired = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.contact_requests.expired");

        metrics.ContactRequestAccepted();
        metrics.ContactRequestDeclined();
        metrics.ContactRequestExpired(4);

        accepted.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags.ShouldBeEmpty();
        declined.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags.ShouldBeEmpty();
        var count = expired.GetMeasurementSnapshot().ShouldHaveSingleItem();
        (count.Value, count.Tags.Count).ShouldBe((4L, 0));
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-privacy")]
    public void TheDropReasons_AreCodes_AndTheNewOneIsPartyErased()
    {
        // The mail dropped because one party was erased right before the send is counted with a code, never with an id or address.
        var source = File.ReadAllText(Path.Combine(SourceTree.MainService, "Main.Application", "Email", "EmailDispatchService.cs"));

        source.ShouldContain("\"party-erased\"");
    }
}
