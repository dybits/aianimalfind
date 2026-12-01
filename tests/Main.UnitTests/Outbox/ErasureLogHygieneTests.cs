using System.Reflection;
using Main.Infrastructure.Outbox;
using Microsoft.Extensions.Logging;

namespace Main.UnitTests.Outbox;

/// <summary>FEAT-026 US-4/S3: the erasure log messages of the dispatcher name the listing id, counts and results only.</summary>
public sealed class ErasureLogHygieneTests
{
    private static readonly string[] _forbidden = ["author", "text", "point", "location", "email", "e-mail", "payload"];

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S3")]
    public void ErasureMessages_NameNoAuthorTextPointOrPayload()
    {
        var messages = typeof(OutboxLog).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Select(method => method.GetCustomAttribute<LoggerMessageAttribute>())
            .OfType<LoggerMessageAttribute>()
            .Where(attribute => attribute.EventId is 8708 or 8709 or 8710)
            .ToList();

        messages.Select(m => m.EventId).Order().ShouldBe([8708, 8709, 8710]);
        foreach (var message in messages)
        {
            foreach (var word in _forbidden)
            {
                message.Message!.ShouldNotContain(word, Case.Insensitive, $"event {message.EventId} must not name {word}");
            }
        }
    }
}
