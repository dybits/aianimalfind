using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace AIAnimalFind.Web.UnitTests.Security;

/// <summary>
/// Keeps the <c>[Trait("AC", ...)]</c> tags honest, because QA builds the traceability from them: every tag points at a
/// scenario that exists in the FEAT-004 story, and every scenario that unit tests are supposed to cover has a tagged test.
/// Tags carry the feature (<c>FEAT-004/US-1/S2</c>) and only the <c>FEAT-004/</c> prefix is accepted here.
/// <para>
/// Manual only (no unit test): US-1/S7 (the double-submit guard is JavaScript; a bUnit test still asserts the
/// <c>data-</c> hook and is tagged, so the scenario is listed as covered). Pending PR B (Google sign-in): all of US-3 and
/// US-8/S6 (the nonce verifier lives in the Google script). The JavaScript itself, real browser cookies and CSP enforcement,
/// multi-tab refresh against real Auth and the keyboard and screen-reader pass are manual checks of Session WA.
/// </para>
/// </summary>
public sealed partial class AcceptanceTraceabilityTests
{
    // Gherkin scenarios per story (01-story.md amended by 02-architecture.md section 12); an outline counts once.
    private static readonly Dictionary<int, int> _scenarioCounts = new()
    {
        [1] = 8,
        [2] = 7,
        [3] = 11,
        [4] = 9,
        [5] = 6,
        [6] = 5,
        [7] = 4,
        [8] = 8,
    };

    // Scenarios that wait for PR B (Google sign-in). PR B empties this list and tags the tests.
    private static readonly string[] _pendingPrB =
    [
        "FEAT-004/US-3/S1", "FEAT-004/US-3/S2", "FEAT-004/US-3/S3", "FEAT-004/US-3/S4", "FEAT-004/US-3/S5", "FEAT-004/US-3/S6",
        "FEAT-004/US-3/S7", "FEAT-004/US-3/S8", "FEAT-004/US-3/S9", "FEAT-004/US-3/S10", "FEAT-004/US-3/S11",
        "FEAT-004/US-8/S6",
    ];

    private static List<string> AllScenarios() =>
    [
        .. _scenarioCounts.SelectMany(story => Enumerable.Range(1, story.Value).Select(number => $"FEAT-004/US-{story.Key}/S{number}")),
    ];

    private static List<string> AllTags() =>
    [
        .. typeof(AcceptanceTraceabilityTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .SelectMany(method => method.GetCustomAttributes<TraitAttribute>())
            .Where(trait => trait.Name == "AC")
            .Select(trait => trait.Value),
    ];

    [GeneratedRegex(@"^FEAT-004/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex ScenarioTag();

    private static void ValidateTag(string tag)
    {
        var scenario = ScenarioTag().Match(tag);
        if (!scenario.Success)
        {
            tag.ShouldMatch(@"^FEAT-004/(BR-\d+|NFR-[A-Za-z]+)$", "only FEAT-004 tags exist: FEAT-004/US-n/Sk, FEAT-004/BR-n or FEAT-004/NFR-x");
            return;
        }

        var story = int.Parse(scenario.Groups["story"].Value, CultureInfo.InvariantCulture);
        var number = int.Parse(scenario.Groups["scenario"].Value, CultureInfo.InvariantCulture);
        _scenarioCounts.ShouldContainKey(story, tag);
        number.ShouldBeInRange(1, _scenarioCounts[story], tag);
    }

    [Fact]
    [Trait("AC", "FEAT-004/NFR-Traceability")]
    public void StoryCounts_AreTheFiftyEightScenariosOfTheStory()
    {
        AllScenarios().Count.ShouldBe(58);
    }

    [Fact]
    [Trait("AC", "FEAT-004/NFR-Traceability")]
    public void Tags_Used_AreScenariosOfTheStoryOrNamedRulesAndNeverOutOfRange()
    {
        foreach (var tag in AllTags().Distinct())
        {
            ValidateTag(tag);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/NFR-Traceability")]
    public void Scenarios_ThatUnitTestsMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();
        var required = AllScenarios().Except(_pendingPrB).ToList();

        required.Count.ShouldBe(58 - _pendingPrB.Length);
        required.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/NFR-Traceability")]
    public void PendingScenarios_AreTheGoogleSignInOnesAndHaveNoTestsYet()
    {
        var all = AllScenarios();
        _pendingPrB.ShouldAllBe(tag => all.Contains(tag));
        _pendingPrB.Distinct().Count().ShouldBe(_pendingPrB.Length);
        _pendingPrB.Where(tag => tag.StartsWith("FEAT-004/US-3/", StringComparison.Ordinal)).Count().ShouldBe(_scenarioCounts[3]);

        var tags = AllTags().ToHashSet();
        _pendingPrB.Where(tags.Contains).ShouldBeEmpty("a pending scenario that now has a test must be removed from the pending list");
    }

    [Theory]
    [Trait("AC", "FEAT-004/NFR-Traceability")]
    [InlineData("FEAT-004/US-1/S9")]
    [InlineData("FEAT-004/US-3/S12")]
    [InlineData("FEAT-004/US-9/S1")]
    [InlineData("FEAT-004/US-1/S0")]
    [InlineData("FEAT-003/US-1/S1")]
    [InlineData("US-1/S1")]
    [InlineData("FEAT-004/X")]
    public void Validation_RejectsOutOfRangeAndForeignTags(string tag)
    {
        Should.Throw<ShouldAssertException>(() => ValidateTag(tag));
    }

    [Theory]
    [Trait("AC", "FEAT-004/NFR-Traceability")]
    [InlineData("FEAT-004/US-1/S8")]
    [InlineData("FEAT-004/US-3/S11")]
    [InlineData("FEAT-004/US-4/S9")]
    [InlineData("FEAT-004/US-8/S8")]
    [InlineData("FEAT-004/BR-8")]
    public void Validation_AcceptsScenariosOfTheStories(string tag)
    {
        Should.NotThrow(() => ValidateTag(tag));
    }
}
