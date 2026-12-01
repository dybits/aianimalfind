using System.Reflection;
using AiAnalysis.Application.Observability;
using Microsoft.Extensions.Logging;

namespace AiAnalysis.UnitTests.Infrastructure;

/// <summary>FEAT-026 US-4/S3: the erasure log messages name the listing id and counts only, never the author reference, text, traits, point or an e-mail.</summary>
public sealed class ErasureLogHygieneTests
{
    private static readonly string[] _forbidden = ["authorref", "author ref", "text", "trait", "point", "location", "email", "e-mail", "etag"];

    private static IEnumerable<LoggerMessageAttribute> ErasureMessages() =>
        typeof(AiLog).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Select(method => method.GetCustomAttribute<LoggerMessageAttribute>())
            .OfType<LoggerMessageAttribute>()
            .Where(attribute => attribute.EventId is >= 9210 and <= 9215);

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S3")]
    public void ErasureMessages_AreTheSixNewEvents_AndOnlyHaveIdCountAndCodePlaceholders()
    {
        var messages = ErasureMessages().ToList();
        messages.Select(m => m.EventId).Order().ShouldBe([9210, 9211, 9212, 9213, 9214, 9215]);

        foreach (var message in messages)
        {
            var template = message.Message!;
            foreach (var word in _forbidden)
            {
                template.ShouldNotContain(word, Case.Insensitive, $"event {message.EventId} must not name {word}");
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S2")]
    public void TheFailureEvent_IsAnError_ThatCanBeAlertedOn()
    {
        ErasureMessages().Single(m => m.EventId == 9211).Level.ShouldBe(LogLevel.Error);
        ErasureMessages().Single(m => m.EventId == 9212).Level.ShouldBe(LogLevel.Error);
    }
}
