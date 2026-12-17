using System.Reflection;
using System.Text.RegularExpressions;

namespace Auth.UnitTests.Security;

/// <summary>
/// Keeps the <c>[Trait("AC", ...)]</c> tags honest, because QA builds the traceability from them: every tag points at a
/// scenario that exists in the story, and every scenario that unit tests are supposed to cover has at least one test.
/// Scenarios that only a running host or database can show are verified by the manual checklist in the README.
/// <para>
/// FEAT-001 tags are plain (<c>US-1/S2</c>). FEAT-002 re-uses the story numbers US-1..US-3 with different scenarios, so its
/// tags carry the feature (<c>FEAT-002/US-1/S2</c>) and are validated against FEAT-002's own counts. FEAT-003 does the same
/// (<c>FEAT-003/US-1/S2</c>, <c>FEAT-003/BR-2</c>). Any other <c>FEAT-nnn/</c> prefix is rejected. FEAT-002 scenarios that
/// only the manual session can show (no unit test): US-2/S4 (agents never see the value: procedure plus guard hook), US-2/S5
/// (role evidence), US-3/S2, US-3/S3 and US-3/S4 (README review).
/// </para>
/// <para>
/// FEAT-003 scenarios without a unit test (manual or documentation only): US-2/S4 and US-2/S6 (redirect flow, not applicable,
/// ADR-0009), US-3/S3 (accepted 15-minute window, README), US-4/S5 (README), US-12/S5 (README plus live sessions) and US-12/S6
/// (the CI exit code).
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

    // FEAT-003 (01-story.md, amended by 02-architecture.md section 12): scenarios per story; a Scenario Outline counts once.
    private static readonly Dictionary<int, int> _feature003ScenarioCounts = new()
    {
        [1] = 11,
        [2] = 7,
        [3] = 8,
        [4] = 5,
        [5] = 13,
        [6] = 10,
        [7] = 8,
        [8] = 5,
        [9] = 4,
        [10] = 6,
        [11] = 3,
        [12] = 6,
    };

    // FEAT-003 scenarios that have at least one unit test. PR A (Google sign-in) and PR B (roles: US-5..US-10, the role part of
    // US-11 and US-12/S4) are complete. Not listed on purpose (manual or documentation only): US-2/S4 and US-2/S6, US-3/S3,
    // US-4/S5, US-12/S5, US-12/S6.
    private static readonly string[] _feature003CoveredByUnitTests =
    [
        "FEAT-003/US-1/S1", "FEAT-003/US-1/S2", "FEAT-003/US-1/S3", "FEAT-003/US-1/S4", "FEAT-003/US-1/S5", "FEAT-003/US-1/S6",
        "FEAT-003/US-1/S7", "FEAT-003/US-1/S8", "FEAT-003/US-1/S9", "FEAT-003/US-1/S10", "FEAT-003/US-1/S11",
        "FEAT-003/US-2/S1", "FEAT-003/US-2/S2", "FEAT-003/US-2/S3", "FEAT-003/US-2/S5", "FEAT-003/US-2/S7",
        "FEAT-003/US-3/S1", "FEAT-003/US-3/S2", "FEAT-003/US-3/S4", "FEAT-003/US-3/S5", "FEAT-003/US-3/S6", "FEAT-003/US-3/S7", "FEAT-003/US-3/S8",
        "FEAT-003/US-4/S1", "FEAT-003/US-4/S2", "FEAT-003/US-4/S3", "FEAT-003/US-4/S4",
        "FEAT-003/US-5/S1", "FEAT-003/US-5/S2", "FEAT-003/US-5/S3", "FEAT-003/US-5/S4", "FEAT-003/US-5/S5", "FEAT-003/US-5/S6", "FEAT-003/US-5/S7",
        "FEAT-003/US-5/S8", "FEAT-003/US-5/S9", "FEAT-003/US-5/S10", "FEAT-003/US-5/S11", "FEAT-003/US-5/S12", "FEAT-003/US-5/S13",
        "FEAT-003/US-6/S1", "FEAT-003/US-6/S2", "FEAT-003/US-6/S3", "FEAT-003/US-6/S4", "FEAT-003/US-6/S5", "FEAT-003/US-6/S6", "FEAT-003/US-6/S7",
        "FEAT-003/US-6/S8", "FEAT-003/US-6/S9", "FEAT-003/US-6/S10",
        "FEAT-003/US-7/S1", "FEAT-003/US-7/S2", "FEAT-003/US-7/S3", "FEAT-003/US-7/S4", "FEAT-003/US-7/S5", "FEAT-003/US-7/S6", "FEAT-003/US-7/S7",
        "FEAT-003/US-7/S8",
        "FEAT-003/US-8/S1", "FEAT-003/US-8/S2", "FEAT-003/US-8/S3", "FEAT-003/US-8/S4", "FEAT-003/US-8/S5",
        "FEAT-003/US-9/S1", "FEAT-003/US-9/S2", "FEAT-003/US-9/S3", "FEAT-003/US-9/S4",
        "FEAT-003/US-10/S1", "FEAT-003/US-10/S2", "FEAT-003/US-10/S3", "FEAT-003/US-10/S4", "FEAT-003/US-10/S5", "FEAT-003/US-10/S6",
        "FEAT-003/US-11/S1", "FEAT-003/US-11/S2", "FEAT-003/US-11/S3",
        "FEAT-003/US-12/S1", "FEAT-003/US-12/S2", "FEAT-003/US-12/S3", "FEAT-003/US-12/S4",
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

    [GeneratedRegex(@"^FEAT-003/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex Feature003ScenarioTag();

    // FEAT-010 scenarios whose Auth part has at least one unit test. Not here: US-1/S4 (cancel is a link, Web), US-2/S1, S3-S7 (Main and Web),
    // US-4 (Web). US-2/S5 (re-registering gives a new account) follows from the new id and is covered by the registration tests plus the cascade.
    private static readonly string[] _feature010CoveredByUnitTests =
    [
        "FEAT-010/US-1/S1", "FEAT-010/US-1/S2", "FEAT-010/US-1/S3", "FEAT-010/US-1/S5", "FEAT-010/US-1/S6",
        "FEAT-010/US-2/S2", "FEAT-010/US-2/S8",
        "FEAT-010/US-3/S1", "FEAT-010/US-3/S2", "FEAT-010/US-3/S3", "FEAT-010/US-3/S4", "FEAT-010/US-3/S5",
    ];

    [GeneratedRegex(@"^FEAT-010/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex Feature010ScenarioTag();

    // FEAT-010 (01-story.md): scenarios per story. Numbering follows the story text (US-1 S1-6, US-2 S1-8, US-3 S1-5, US-4 S1-3).
    private static readonly Dictionary<int, int> _feature010ScenarioCounts = new()
    {
        [1] = 6,
        [2] = 8,
        [3] = 5,
        [4] = 3,
    };

    // FEAT-012 (01-story.md): US-1 12 scenarios (S1 happy path ... S12 spam-folder wording), US-2 2 scenarios (S1 metrics, S2 authorization).
    private static readonly Dictionary<int, int> _feature012ScenarioCounts = new()
    {
        [1] = 12,
        [2] = 2,
    };

    // FEAT-012 scenarios whose Auth part has at least one unit test. Not here: US-1/S12 (the spam-folder sentence is Web text, tested there).
    private static readonly string[] _feature012CoveredByUnitTests =
    [
        "FEAT-012/US-1/S1", "FEAT-012/US-1/S6", "FEAT-012/US-1/S7", "FEAT-012/US-1/S9", "FEAT-012/US-1/S10", "FEAT-012/US-1/S11", "FEAT-012/US-1/S2", "FEAT-012/US-1/S3", "FEAT-012/US-1/S4", "FEAT-012/US-1/S5", "FEAT-012/US-1/S8", "FEAT-012/US-2/S1",
    ];

    [GeneratedRegex(@"^FEAT-012/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex Feature012ScenarioTag();

    // FEAT-013 (01-story.md): US-1 6, US-2 6, US-3 6, US-4 7, US-5 2 scenarios (numbered in the order of the story text).
    private static readonly Dictionary<int, int> _feature013ScenarioCounts = new()
    {
        [1] = 6,
        [2] = 6,
        [3] = 6,
        [4] = 7,
        [5] = 2,
    };

    // FEAT-013 scenarios whose Auth part has at least one unit test. Not here: US-3/S5 (the provider failure on resend is the 503 mapping, tagged under S4), US-4/S1-S5 (banner and contact restriction: Web and Main).
    private static readonly string[] _feature013CoveredByUnitTests =
    [
        "FEAT-013/US-1/S1", "FEAT-013/US-1/S2", "FEAT-013/US-1/S3", "FEAT-013/US-1/S4", "FEAT-013/US-1/S5", "FEAT-013/US-1/S6",
        "FEAT-013/US-2/S1", "FEAT-013/US-2/S2", "FEAT-013/US-2/S3", "FEAT-013/US-2/S4", "FEAT-013/US-2/S5", "FEAT-013/US-2/S6",
        "FEAT-013/US-3/S1", "FEAT-013/US-3/S2", "FEAT-013/US-3/S3", "FEAT-013/US-3/S4", "FEAT-013/US-3/S6",
        "FEAT-013/US-4/S6", "FEAT-013/US-4/S7",
        "FEAT-013/US-5/S1", "FEAT-013/US-5/S2",
    ];

    [GeneratedRegex(@"^FEAT-013/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex Feature013ScenarioTag();

    // FEAT-030 (01-story.md): US-1 9 scenarios (S1 grant Moderator, S2 grant Admin, S3 unverified refused, S4 Google non-authoritative refused,
    // S5 Google authoritative still eligible, S6 loses eligibility before the click, S7 deleted before the click, S8 eligible after reload,
    // S9 non-Admins), US-2 2 scenarios (S1 lookup shows the state, S2 Admin only), US-3 2 scenarios (S1 hand-verified, S2 Google keeps its record).
    private static readonly Dictionary<int, int> _feature030ScenarioCounts = new()
    {
        [1] = 9,
        [2] = 2,
        [3] = 2,
    };

    // FEAT-030 scenarios whose Auth part has at least one unit test.
    private static readonly string[] _feature030CoveredByUnitTests =
    [
        "FEAT-030/US-1/S1", "FEAT-030/US-1/S2", "FEAT-030/US-1/S3", "FEAT-030/US-1/S4", "FEAT-030/US-1/S5", "FEAT-030/US-1/S6", "FEAT-030/US-1/S7", "FEAT-030/US-1/S8", "FEAT-030/US-1/S9",
        "FEAT-030/US-2/S1", "FEAT-030/US-2/S2",
        "FEAT-030/US-3/S1", "FEAT-030/US-3/S2",
    ];

    [GeneratedRegex(@"^FEAT-030/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex Feature030ScenarioTag();

    // FEAT-040 (01-story.md as amended by 02-architecture.md section 12): US-1 10 scenarios, US-2 5, US-3 9, US-4 4, US-5 4, US-6 1 (S2, the admin list, is dropped: D8).
    private static readonly Dictionary<int, int> _feature040ScenarioCounts = new()
    {
        [1] = 10,
        [2] = 5,
        [3] = 9,
        [4] = 4,
        [5] = 4,
        [6] = 1,
    };

    // FEAT-040 scenarios whose Auth part has at least one unit test. Manual only (LocalDB, 9.2, the database behaviour): the real update lock and the blocking of
    // US-1 S3, the deadlock retry and the real per-user lock of the question (US-1 S6, S9). Not here, on purpose: US-2 S3-S5 (sessions, the same address, the sign-in
    // answer: existing behaviour of the deletion and of Identity, checked in 9.2 step 3), US-3 S2-S6 and S8 (Web), US-4 S1 and S3 (Web), US-5 S2 (the release check 9.1,
    // by the orchestrator) and S4 (no mail is written anywhere: no code path exists, see the isolation tests). US-6 S2, the admin list, is dropped (D8).
    private static readonly string[] _feature040CoveredByUnitTests =
    [
        "FEAT-040/US-1/S1", "FEAT-040/US-1/S2", "FEAT-040/US-1/S3", "FEAT-040/US-1/S4", "FEAT-040/US-1/S5", "FEAT-040/US-1/S6", "FEAT-040/US-1/S7", "FEAT-040/US-1/S8",
        "FEAT-040/US-1/S9", "FEAT-040/US-1/S10",
        "FEAT-040/US-2/S1", "FEAT-040/US-2/S2",
        "FEAT-040/US-3/S1", "FEAT-040/US-3/S7", "FEAT-040/US-3/S9",
        "FEAT-040/US-4/S2",
        "FEAT-040/US-5/S1", "FEAT-040/US-5/S3",
        "FEAT-040/US-6/S1",
    ];

    [GeneratedRegex(@"^FEAT-040/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex Feature040ScenarioTag();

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
                ValidateFeatureTag(tag);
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

    private static void ValidateFeatureTag(string tag)
    {
        if (tag.StartsWith("FEAT-003/", StringComparison.Ordinal))
        {
            ValidateFeatureTag(tag, Feature003ScenarioTag(), @"^FEAT-003/BR-\d+$", _feature003ScenarioCounts);
        }
        else if (tag.StartsWith("FEAT-019/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(@"^FEAT-019/(US-[1-3](/S\d+)?|BR-\d+|NFR-[A-Za-z]+|Q\d)$");
        }
        else if (tag.StartsWith("FEAT-018/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(@"^FEAT-018/(US-[1-7]/S\d+|BR-\d+|NFR-[A-Za-z]+)$");
        }
        else if (tag.StartsWith("FEAT-010/", StringComparison.Ordinal))
        {
            ValidateFeatureTag(tag, Feature010ScenarioTag(), @"^FEAT-010/(BR-\d+|NFR-[A-Za-z]+)$", _feature010ScenarioCounts);
        }
        else if (tag.StartsWith("FEAT-012/", StringComparison.Ordinal))
        {
            ValidateFeatureTag(tag, Feature012ScenarioTag(), @"^FEAT-012/(BR-\d+|NFR-[A-Za-z]+)$", _feature012ScenarioCounts);
        }
        else if (tag.StartsWith("FEAT-013/", StringComparison.Ordinal))
        {
            ValidateFeatureTag(tag, Feature013ScenarioTag(), @"^FEAT-013/(BR-\d+|NFR-[A-Za-z]+)$", _feature013ScenarioCounts);
        }
        else if (tag.StartsWith("FEAT-030/", StringComparison.Ordinal))
        {
            ValidateFeatureTag(tag, Feature030ScenarioTag(), @"^FEAT-030/(BR-\d+|NFR-[A-Za-z]+)$", _feature030ScenarioCounts);
        }
        else if (tag.StartsWith("FEAT-040/", StringComparison.Ordinal))
        {
            ValidateFeatureTag(tag, Feature040ScenarioTag(), @"^FEAT-040/(BR-\d+|NFR-[A-Za-z]+)$", _feature040ScenarioCounts);
        }
        else
        {
            ValidateFeatureTag(tag, Feature002ScenarioTag(), @"^FEAT-002/BR-\d+$", _feature002ScenarioCounts);
        }
    }

    private static void ValidateFeatureTag(string tag, Regex scenarioTag, string rulePattern, Dictionary<int, int> counts)
    {
        var scenario = scenarioTag.Match(tag);
        if (!scenario.Success)
        {
            tag.ShouldMatch(rulePattern, "only FEAT-002 and FEAT-003 tags exist: FEAT-nnn/US-n/Sk or FEAT-nnn/BR-n");
            return;
        }

        var story = int.Parse(scenario.Groups["story"].Value, System.Globalization.CultureInfo.InvariantCulture);
        var number = int.Parse(scenario.Groups["scenario"].Value, System.Globalization.CultureInfo.InvariantCulture);
        counts.ShouldContainKey(story, tag);
        number.ShouldBeInRange(1, counts[story], tag);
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

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public void Feature003Scenarios_ThatUnitTestsMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _feature003CoveredByUnitTests.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Traceability")]
    public void Feature010Scenarios_ThatAuthTestsMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _feature010CoveredByUnitTests.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-012/NFR-Traceability")]
    public void Feature012Scenarios_ThatAuthTestsMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _feature012CoveredByUnitTests.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-Traceability")]
    public void Feature013Scenarios_ThatAuthTestsMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _feature013CoveredByUnitTests.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-030/NFR-Traceability")]
    public void Feature030Scenarios_ThatAuthTestsMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _feature030CoveredByUnitTests.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S1")]
    public void Feature040Scenarios_ThatAuthTestsMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _feature040CoveredByUnitTests.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("FEAT-040/US-1/S11")]
    [InlineData("FEAT-040/US-6/S2")]
    [InlineData("FEAT-040/US-7/S1")]
    [InlineData("FEAT-040/US-3/S10")]
    [InlineData("FEAT-040/X")]
    public void Feature040Validation_RejectsScenariosThatDoNotExist(string tag)
    {
        Should.Throw<ShouldAssertException>(() => ValidateFeatureTag(tag));
    }

    [Theory]
    [InlineData("FEAT-040/US-1/S10")]
    [InlineData("FEAT-040/US-6/S1")]
    [InlineData("FEAT-040/BR-3")]
    public void Feature040Validation_AcceptsScenariosOfTheStories(string tag)
    {
        Should.NotThrow(() => ValidateFeatureTag(tag));
    }

    [Theory]
    [InlineData("FEAT-030/US-1/S10")]
    [InlineData("FEAT-030/US-4/S1")]
    [InlineData("FEAT-030/X")]
    [InlineData("FEAT-013/US-1/S7")]
    [InlineData("FEAT-013/US-4/S8")]
    [InlineData("FEAT-013/US-5/S3")]
    [InlineData("FEAT-013/US-6/S1")]
    [InlineData("FEAT-013/X")]
    [InlineData("FEAT-012/US-1/S13")]
    [InlineData("FEAT-012/US-2/S3")]
    [InlineData("FEAT-012/US-3/S1")]
    [InlineData("FEAT-012/X")]
    [InlineData("FEAT-002/US-1/S10")]
    [InlineData("FEAT-002/US-4/S1")]
    [InlineData("FEAT-004/US-1/S1")]
    [InlineData("FEAT-002/X")]
    [InlineData("FEAT-003/US-1/S12")]
    [InlineData("FEAT-003/US-13/S1")]
    [InlineData("FEAT-003/US-1/S0")]
    [InlineData("FEAT-003/X")]
    [InlineData("FEAT-010/US-1/S7")]
    [InlineData("FEAT-010/US-2/S9")]
    [InlineData("FEAT-010/US-2/AI")]
    [InlineData("FEAT-010/US-5/S1")]
    public void FeatureValidation_RejectsOutOfRangeAndForeignFeatureTags(string tag)
    {
        Should.Throw<ShouldAssertException>(() => ValidateFeatureTag(tag));
    }

    [Theory]
    [InlineData("FEAT-002/US-1/S9")]
    [InlineData("FEAT-002/US-2/S5")]
    [InlineData("FEAT-002/US-3/S4")]
    [InlineData("FEAT-002/BR-3")]
    [InlineData("FEAT-003/US-1/S11")]
    [InlineData("FEAT-003/US-5/S13")]
    [InlineData("FEAT-003/US-12/S6")]
    [InlineData("FEAT-003/BR-2")]
    [InlineData("FEAT-010/US-1/S6")]
    [InlineData("FEAT-010/US-2/S8")]
    [InlineData("FEAT-010/US-3/S5")]
    [InlineData("FEAT-010/US-4/S3")]
    [InlineData("FEAT-010/BR-3")]
    [InlineData("FEAT-010/NFR-Retry")]
    [InlineData("FEAT-012/US-1/S12")]
    [InlineData("FEAT-012/US-2/S2")]
    [InlineData("FEAT-012/BR-6")]
    [InlineData("FEAT-013/US-4/S7")]
    [InlineData("FEAT-013/BR-8")]
    [InlineData("FEAT-013/NFR-Privacy")]
    [InlineData("FEAT-030/US-1/S9")]
    [InlineData("FEAT-030/US-3/S2")]
    [InlineData("FEAT-030/NFR-Audit")]
    [InlineData("FEAT-012/NFR-Privacy")]
    public void FeatureValidation_AcceptsScenariosOfTheFeatureStories(string tag)
    {
        Should.NotThrow(() => ValidateFeatureTag(tag));
    }
}
