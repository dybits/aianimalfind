using System.Reflection;
using System.Text.RegularExpressions;

namespace Auth.UnitTests.Security;

/// <summary>
/// Keeps the <c>[Trait("AC", ...)]</c> tags honest, because QA builds the traceability from them: every tag points at a
/// scenario that exists in the story, and every scenario that unit tests are supposed to cover has at least one test.
/// Scenarios that only a running host or database can show are verified by the manual checklist in the README.
/// <para>
/// FEAT-001 tags are plain (<c>US-1/S2</c>). FEAT-002 re-uses the story numbers US-1..US-3 with different scenarios, so its
/// tags carry the feature (<c>FEAT-002/US-1/S2</c>) and are validated against FEAT-002's own counts. Any other
/// <c>FEAT-nnn/</c> prefix is rejected. FEAT-002 scenarios that only the manual session can show (no unit test): US-2/S4
/// (agents never see the value: procedure plus guard hook), US-2/S5 (role evidence), US-3/S2, US-3/S3 and US-3/S4 (README review).
/// </para>
/// </summary>
public sealed partial class AcceptanceTraceabilityTests
{
    // Number of Gherkin scenarios per story (01-story.md, revision 3).
    private static readonly Dictionary<int, int> _scenarioCounts = new()
    {
        [1] = 4,
        [2] = 6,
        [3] = 6,
        [4] = 8,
        [5] = 6,
        [6] = 6,
        [7] = 5,
        [8] = 7,
        [9] = 3,
        [10] = 5,
        [11] = 5,
        [12] = 3,
    };

    // Scenarios of US-2..US-12 that have at least one unit test.
    private static readonly string[] _coveredByUnitTests =
    [
        "US-2/S2", "US-2/S3", "US-2/S4",
        "US-3/S1", "US-3/S2", "US-3/S4", "US-3/S5", "US-3/S6",
        "US-4/S1", "US-4/S2", "US-4/S3", "US-4/S4", "US-4/S5", "US-4/S6", "US-4/S7", "US-4/S8",
        "US-5/S1", "US-5/S2", "US-5/S3", "US-5/S4", "US-5/S5", "US-5/S6",
        "US-6/S1", "US-6/S2", "US-6/S3", "US-6/S4", "US-6/S5", "US-6/S6",
        "US-7/S1", "US-7/S2", "US-7/S3", "US-7/S4", "US-7/S5",
        "US-8/S1", "US-8/S2", "US-8/S3", "US-8/S4", "US-8/S5", "US-8/S6", "US-8/S7",
        "US-9/S1", "US-9/S2", "US-9/S3",
        "US-10/S2",
        "US-12/S1", "US-12/S2", "US-12/S3",
    ];

    // FEAT-002 (01-story.md): US-1 has 9 scenarios (the "required secret missing" outline counts once), US-2 has 5, US-3 has 4.
    private static readonly Dictionary<int, int> _feature002ScenarioCounts = new()
    {
        [1] = 9,
        [2] = 5,
        [3] = 4,
    };

    // FEAT-002 scenarios that have at least one unit test.
    private static readonly string[] _feature002CoveredByUnitTests =
    [
        "FEAT-002/US-1/S1", "FEAT-002/US-1/S2", "FEAT-002/US-1/S3", "FEAT-002/US-1/S4", "FEAT-002/US-1/S5",
        "FEAT-002/US-1/S6", "FEAT-002/US-1/S7", "FEAT-002/US-1/S8", "FEAT-002/US-1/S9",
        "FEAT-002/US-2/S1", "FEAT-002/US-2/S2", "FEAT-002/US-2/S3",
        "FEAT-002/US-3/S1",
    ];

    private static List<string> AllTags() =>
    [
        .. typeof(AcceptanceTraceabilityTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .SelectMany(method => method.GetCustomAttributes<TraitAttribute>())
            .Where(trait => trait.Name == "AC")
            .Select(trait => trait.Value),
    ];

    [GeneratedRegex(@"^US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex ScenarioTag();

    [GeneratedRegex(@"^FEAT-002/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex Feature002ScenarioTag();

    [GeneratedRegex(@"^FEAT-\d+/")]
    private static partial Regex AnyFeaturePrefix();

    [Fact]
    [Trait("AC", "US-10/S2")]
    [Trait("AC", "FEAT-002/US-1/S9")]
    public void Tags_Used_AreScenariosOfTheStoryOrNamedRulesAndNeverOutOfRange()
    {
        foreach (var tag in AllTags().Distinct())
        {
            if (AnyFeaturePrefix().IsMatch(tag))
            {
                ValidateFeature002Tag(tag);
                continue;
            }

            var scenario = ScenarioTag().Match(tag);
            if (!scenario.Success)
            {
                tag.ShouldMatch(@"^(BR-\d+|NFR-[A-Za-z]+)$");
                continue;
            }

            var story = int.Parse(scenario.Groups["story"].Value, System.Globalization.CultureInfo.InvariantCulture);
            var number = int.Parse(scenario.Groups["scenario"].Value, System.Globalization.CultureInfo.InvariantCulture);
            _scenarioCounts.ShouldContainKey(story, tag);
            number.ShouldBeInRange(1, _scenarioCounts[story], tag);
        }
    }

    private static void ValidateFeature002Tag(string tag)
    {
        var scenario = Feature002ScenarioTag().Match(tag);
        if (!scenario.Success)
        {
            tag.ShouldMatch(@"^FEAT-002/BR-\d+$", "only FEAT-002 tags exist: FEAT-002/US-n/Sk or FEAT-002/BR-n");
            return;
        }

        var story = int.Parse(scenario.Groups["story"].Value, System.Globalization.CultureInfo.InvariantCulture);
        var number = int.Parse(scenario.Groups["scenario"].Value, System.Globalization.CultureInfo.InvariantCulture);
        _feature002ScenarioCounts.ShouldContainKey(story, tag);
        number.ShouldBeInRange(1, _feature002ScenarioCounts[story], tag);
    }

    [Fact]
    [Trait("AC", "US-10/S2")]
    public void Scenarios_ThatUnitTestsMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _coveredByUnitTests.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S9")]
    public void Feature002Scenarios_ThatUnitTestsMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _feature002CoveredByUnitTests.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("FEAT-002/US-1/S10")]
    [InlineData("FEAT-002/US-4/S1")]
    [InlineData("FEAT-003/US-1/S1")]
    [InlineData("FEAT-002/X")]
    public void Feature002Validation_RejectsOutOfRangeAndForeignFeatureTags(string tag)
    {
        Should.Throw<ShouldAssertException>(() => ValidateFeature002Tag(tag));
    }

    [Theory]
    [InlineData("FEAT-002/US-1/S9")]
    [InlineData("FEAT-002/US-2/S5")]
    [InlineData("FEAT-002/US-3/S4")]
    [InlineData("FEAT-002/BR-3")]
    public void Feature002Validation_AcceptsScenariosOfTheFeature002Story(string tag)
    {
        Should.NotThrow(() => ValidateFeature002Tag(tag));
    }
}
