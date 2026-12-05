using System.Reflection;
using System.Text.RegularExpressions;
using Main.Application.Observability;
using Main.Application.Results;
using Microsoft.Extensions.Logging;

namespace Main.UnitTests.Matches;

/// <summary>The log events 8854-8856 and the result member of FEAT-029 carry ids and codes only (T4).</summary>
public sealed partial class MatchConfirmObservabilityTests
{
    [GeneratedRegex(@"\{(?<name>[A-Za-z]+)\}")]
    private static partial Regex Placeholder();

    private static List<LoggerMessageAttribute> Events() =>
    [
        .. typeof(MainLog).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .SelectMany(method => method.GetCustomAttributes<LoggerMessageAttribute>())
            .Where(attribute => attribute.EventId is >= 8854 and <= 8856),
    ];

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Privacy")]
    public void TheThreeMatchConfirmationEvents_Exist_WithUniqueIds()
    {
        Events().Select(e => e.EventId).Order().ShouldBe([8854, 8855, 8856]);
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Privacy")]
    public void NoPlaceholderOfTheNewEvents_CouldHoldAnAddressOrATitle()
    {
        foreach (var attribute in Events())
        {
            foreach (Match placeholder in Placeholder().Matches(attribute.Message!))
            {
                var name = placeholder.Groups["name"].Value.ToLowerInvariant();
                name.ShouldNotContain("email");
                name.ShouldNotContain("title");
                name.ShouldNotContain("address");
                name.ShouldNotContain("chip");
            }
        }
    }

    [Fact]
    public void ConflictWithARelatedId_CarriesTheIdAndTheCode()
    {
        var id = Guid.NewGuid();

        var result = OperationResult<int>.Conflict(ResultCodes.MatchRequestReceived, id);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe("match-request-received");
        result.RelatedId.ShouldBe(id);
        OperationResult<int>.Conflict("x").RelatedId.ShouldBeNull();
    }

    [Fact]
    public void TheNewResultCodes_AreTheStableProblemCodes()
    {
        (ResultCodes.MatchDismissed, ResultCodes.MatchConfirmed, ResultCodes.MatchRequestReceived).ShouldBe(("match-dismissed", "match-confirmed", "match-request-received"));
    }
}
