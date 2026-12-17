using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Main.UnitTests.Security;

/// <summary>
/// Keeps the <c>[Trait("AC", ...)]</c> tags honest, because QA builds the traceability from them: every tag points at a scenario
/// of the FEAT-005 story (<c>FEAT-005/US-n/Sk</c>, <c>FEAT-005/BR-n</c> or <c>FEAT-005/NFR-x</c>), and every scenario this PR is
/// supposed to cover has a tagged test. <c>_pending</c> lists the scenarios whose (remaining) part arrives in a later PR; each
/// PR shrinks it, PR 4 emptied it. A pending scenario may already carry tags.
/// <para>
/// Scenarios that only a running host, the database or Blob Storage can show (the spatial index, the applock, the real rowversion,
/// Entra access to Blob) are manual checks of the sessions MA to MD in the README.
/// </para>
/// </summary>
public sealed partial class AcceptanceTraceabilityTests
{
    // Gherkin scenarios per story (01-story.md amended by 02-architecture.md section 12); an outline counts once. 55 in total.
    private static readonly Dictionary<int, int> _scenarioCounts = new()
    {
        [1] = 8,
        [2] = 7,
        [3] = 9,
        [4] = 8,
        [5] = 5,
        [6] = 5,
        [7] = 9,
        [8] = 4,
    };

    // All four PRs: PR 1 (Main foundation, US-1, US-5 public/author detail and photos, US-8 create-time caps, minimal My listings), PR 2 (US-2 contact, US-3 manage), PR 3 (US-4 search, US-2/S7 search part) and PR 4 (US-5/S5 and US-6 and US-7 moderation).
    private static readonly string[] _requiredHere =
    [
        "FEAT-005/US-1/S1", "FEAT-005/US-1/S2", "FEAT-005/US-1/S3", "FEAT-005/US-1/S4",
        "FEAT-005/US-1/S5", "FEAT-005/US-1/S6", "FEAT-005/US-1/S7", "FEAT-005/US-1/S8",
        "FEAT-005/US-2/S7",
        "FEAT-005/US-3/S1", "FEAT-005/US-3/S2", "FEAT-005/US-3/S3", "FEAT-005/US-3/S4", "FEAT-005/US-3/S5", "FEAT-005/US-3/S6", "FEAT-005/US-3/S7", "FEAT-005/US-3/S8",
        "FEAT-005/US-3/S9",
        "FEAT-005/US-4/S1", "FEAT-005/US-4/S2", "FEAT-005/US-4/S3", "FEAT-005/US-4/S4", "FEAT-005/US-4/S5", "FEAT-005/US-4/S6", "FEAT-005/US-4/S7", "FEAT-005/US-4/S8",
        "FEAT-005/US-5/S1", "FEAT-005/US-5/S2", "FEAT-005/US-5/S3", "FEAT-005/US-5/S4", "FEAT-005/US-5/S5",
        "FEAT-005/US-6/S1", "FEAT-005/US-6/S2", "FEAT-005/US-6/S3", "FEAT-005/US-6/S4", "FEAT-005/US-6/S5",
        "FEAT-005/US-7/S1", "FEAT-005/US-7/S2", "FEAT-005/US-7/S3", "FEAT-005/US-7/S4", "FEAT-005/US-7/S5",
        "FEAT-005/US-7/S6", "FEAT-005/US-7/S7", "FEAT-005/US-7/S8", "FEAT-005/US-7/S9",
        "FEAT-005/US-8/S1", "FEAT-005/US-8/S2", "FEAT-005/US-8/S3", "FEAT-005/US-8/S4",
    ];

    // The contact-consent scenarios of FEAT-005 US-2 (S1 to S6) are superseded by FEAT-008 US-5 (private contacts, ADR-0020): the feature,
    // its endpoint and its columns are gone, so their tests were deleted. FEAT-008/US-5/S1 to S8 replace them (see the test below).
    private static readonly string[] _superseded =
    [
        "FEAT-005/US-2/S1", "FEAT-005/US-2/S2", "FEAT-005/US-2/S3", "FEAT-005/US-2/S4", "FEAT-005/US-2/S5", "FEAT-005/US-2/S6",
    ];

    // Nothing is pending: PR 4 (reports, moderation, the staff views and the remaining abuse limits) completes the 55 scenarios.
    private static readonly string[] _pending = [];

    private static List<string> AllScenarios() =>
    [
        .. _scenarioCounts.SelectMany(story => Enumerable.Range(1, story.Value).Select(number => $"FEAT-005/US-{story.Key}/S{number}")),
    ];

    private static List<string> AllTags() =>
    [
        .. typeof(AcceptanceTraceabilityTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .SelectMany(method => method.GetCustomAttributes<TraitAttribute>())
            .Where(trait => trait.Name == "AC")
            .Select(trait => trait.Value),
    ];

    [GeneratedRegex(@"^FEAT-005/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex ScenarioTag();

    private static void ValidateTag(string tag)
    {
        if (tag.StartsWith("FEAT-040/", StringComparison.Ordinal))
        {
            // FEAT-040 (01-story.md as amended by 02-architecture.md section 12): US-1 10, US-2 5, US-3 9, US-4 4, US-5 4 scenarios; US-6 has S1 only (the admin list S2 is dropped, D8).
            tag.ShouldMatch(
                @"^FEAT-040/(US-1/S([1-9]|10)|US-2/S[1-5]|US-3/S[1-9]|US-4/S[1-4]|US-5/S[1-4]|US-6/S1|BR-\d+|NFR-[A-Za-z]+)$",
                "FEAT-040 tags are FEAT-040/US-n/Sk (US-1 S1-10, US-2 S1-5, US-3 S1-9, US-4 S1-4, US-5 S1-4, US-6 S1), FEAT-040/BR-n or FEAT-040/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-037/", StringComparison.Ordinal))
        {
            // FEAT-037 (01-story.md): three user stories (list, one request, Privacy).
            tag.ShouldMatch(@"^FEAT-037/(US-[1-3](/S\d+)?|BR-\d+|NFR-[A-Za-z]+)$", "FEAT-037 tags are FEAT-037/US-n, FEAT-037/US-n/Sk, FEAT-037/BR-n or FEAT-037/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-035/", StringComparison.Ordinal))
        {
            // FEAT-035 (01-story.md): six user stories; tests are tagged with the story (and a scenario when one is meant).
            tag.ShouldMatch(@"^FEAT-035/(US-[1-6](/S\d+)?|BR-\d+|NFR-[A-Za-z]+)$", "FEAT-035 tags are FEAT-035/US-n, FEAT-035/US-n/Sk, FEAT-035/BR-n or FEAT-035/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-028/", StringComparison.Ordinal))
        {
            // FEAT-028 (01-story.md): US-1 7, US-2 7, US-3 7, US-4 3, US-5 2, US-6 5 scenarios.
            tag.ShouldMatch(
                @"^FEAT-028/(US-1/S[1-7]|US-2/S[1-7]|US-3/S[1-7]|US-4/S[1-3]|US-5/S[1-2]|US-6/S[1-5]|BR-\d+|NFR-[A-Za-z]+|ADR-\d+)$",
                "FEAT-028 tags are FEAT-028/US-n/Sk (US-1 S1-7, US-2 S1-7, US-3 S1-7, US-4 S1-3, US-5 S1-2, US-6 S1-5), FEAT-028/BR-n, FEAT-028/NFR-x or FEAT-028/ADR-nnnn");
            return;
        }

        if (tag.StartsWith("FEAT-022/", StringComparison.Ordinal))
        {
            // FEAT-022 (01-story.md): US-1 7, US-2 5, US-3 6, US-4 5, US-5 13, US-6 4 scenarios.
            tag.ShouldMatch(
                @"^FEAT-022/(US-1/S[1-7]|US-2/S[1-5]|US-3/S[1-6]|US-4/S[1-5]|US-5/S([1-9]|1[0-3])|US-6/S[1-4]|BR-\d+|NFR-[A-Za-z]+|ADR-\d+)$",
                "FEAT-022 tags are FEAT-022/US-n/Sk (US-1 S1-7, US-2 S1-5, US-3 S1-6, US-4 S1-5, US-5 S1-13, US-6 S1-4), FEAT-022/BR-n, FEAT-022/NFR-x or FEAT-022/ADR-nnnn");
            return;
        }

        if (tag.StartsWith("FEAT-019/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(@"^FEAT-019/(US-[1-3](/S\d+)?|BR-\d+|NFR-[A-Za-z]+|Q\d)$", "FEAT-019 tags are FEAT-019/US-n/Sk, FEAT-019/BR-n or FEAT-019/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-018/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(@"^FEAT-018/(US-[1-7]/S\d+|BR-\d+|NFR-[A-Za-z]+)$", "FEAT-018 tags are FEAT-018/US-n/Sk, FEAT-018/BR-n or FEAT-018/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-017/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(@"^FEAT-017/(US-([1-9]|1[0-2])/S\d+|BR-\d+|NFR-[A-Za-z]+)$", "FEAT-017 tags are FEAT-017/US-n/Sk, FEAT-017/BR-n or FEAT-017/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-016/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(@"^FEAT-016/(US-[1-8]/S\d+|BR-\d+)$", "FEAT-016 tags are FEAT-016/US-n/Sk or FEAT-016/BR-n");
            return;
        }

        if (tag.StartsWith("FEAT-006/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(@"^FEAT-006/US-[1-3]/S\d+$", "FEAT-006 tags are FEAT-006/US-n/Sk");
            return;
        }

        if (tag.StartsWith("FEAT-008/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(
                @"^FEAT-008/(US-4/S([1-9]|1[0-2])|US-5/S[1-8])$",
                "FEAT-008 tags in Main are FEAT-008/US-4/S1 to S12 and FEAT-008/US-5/S1 to S8");
            return;
        }

        if (tag.StartsWith("FEAT-010/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(
                @"^FEAT-010/(US-1/S[1-6]|US-2/S[1-8]|US-3/S[1-5]|US-4/S[1-3]|BR-[1-9]|NFR-[A-Za-z]+)$",
                "FEAT-010 tags are FEAT-010/US-n/Sk (numbers as in the story: US-1 S1-6, US-2 S1-8, US-3 S1-5, US-4 S1-3), FEAT-010/BR-n or FEAT-010/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-012/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(@"^FEAT-012/(BR-\d+|NFR-[A-Za-z]+|ADR-\d+)$", "FEAT-012 tags in Main are FEAT-012/BR-n, FEAT-012/NFR-x or FEAT-012/ADR-nnnn");
            return;
        }

        if (tag.StartsWith("FEAT-025/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(
                @"^FEAT-025/(US-[1-5](/S\d+)?|BR-\d+|NFR-[A-Za-z]+|T\d+)$",
                "FEAT-025 tags are FEAT-025/US-n(/Sk), FEAT-025/BR-n, FEAT-025/NFR-x or FEAT-025/Tn");
            return;
        }

        if (tag.StartsWith("FEAT-034/", StringComparison.Ordinal))
        {
            // FEAT-034 (01-story.md): US-1 with 13 scenarios.
            tag.ShouldMatch(
                @"^FEAT-034/(US-1/S([1-9]|1[0-3])|BR-\d+|NFR-[A-Za-z]+)$",
                "FEAT-034 tags are FEAT-034/US-1/Sk (S1-13), FEAT-034/BR-n or FEAT-034/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-029/", StringComparison.Ordinal))
        {
            // FEAT-029 (01-story.md): US-1 18, US-2 5, US-3 5, US-4 4 scenarios (US-5 is FEAT-029b).
            tag.ShouldMatch(
                @"^FEAT-029/(US-1/S([1-9]|1[0-8])|US-2/S[1-5]|US-3/S[1-5]|US-4/S[1-4]|BR-\d+|NFR-[A-Za-z]+|T\d+)$",
                "FEAT-029 tags are FEAT-029/US-n/Sk (US-1 S1-18, US-2 S1-5, US-3 S1-5, US-4 S1-4), FEAT-029/BR-n, FEAT-029/NFR-x or FEAT-029/Tn");
            return;
        }

        if (tag.StartsWith("FEAT-032/", StringComparison.Ordinal))
        {
            // FEAT-032 (01-story.md): US-1, US-2 and US-3 with up to twelve scenarios each; arch-n.n names a rule of the architecture document.
            tag.ShouldMatch(
                @"^FEAT-032/(US-[1-3](/S([1-9]|1[0-2]))?|BR-\d+|NFR-[A-Za-z]+|arch-\d+(\.\d+)?)$",
                "FEAT-032 tags are FEAT-032/US-n/Sk, FEAT-032/BR-n, FEAT-032/NFR-x or FEAT-032/arch-n.n");
            return;
        }

        if (tag.StartsWith("FEAT-031/", StringComparison.Ordinal))
        {
            // FEAT-031 (01-story.md): US-1..US-4.
            tag.ShouldMatch(
                @"^FEAT-031/(US-[1-4](/S\d+)?|BR-\d+|NFR-[A-Za-z]+|T\d+)$",
                "FEAT-031 tags are FEAT-031/US-n(/Sk), FEAT-031/BR-n, FEAT-031/NFR-x or FEAT-031/Tn");
            return;
        }

        if (tag.StartsWith("FEAT-026/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(
                @"^FEAT-026/(US-[1-4](/S\d+)?|BR-\d+|NFR-[A-Za-z]+|T\d+)$",
                "FEAT-026 tags are FEAT-026/US-n(/Sk), FEAT-026/BR-n, FEAT-026/NFR-x or FEAT-026/Tn");
            return;
        }

        if (tag.StartsWith("FEAT-013/", StringComparison.Ordinal))
        {
            // FEAT-013 (01-story.md): US-1 6, US-2 6, US-3 6, US-4 7, US-5 2 scenarios; Main covers only the contact restriction of US-4.
            tag.ShouldMatch(
                @"^FEAT-013/(US-1/S[1-6]|US-2/S[1-6]|US-3/S[1-6]|US-4/S[1-7]|US-5/S[1-2]|BR-[1-8]|NFR-[A-Za-z]+|ADR-\d+)$",
                "FEAT-013 tags are FEAT-013/US-n/Sk (US-1 S1-6, US-2 S1-6, US-3 S1-6, US-4 S1-7, US-5 S1-2), FEAT-013/BR-n, FEAT-013/NFR-x or FEAT-013/ADR-nnnn");
            return;
        }

        if (tag.StartsWith("FEAT-011/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(
                @"^FEAT-011/(US-[1-4](/S\d+)?|BR-\d+|NFR-[A-Za-z]+|ADR-\d+)$",
                "FEAT-011 tags are FEAT-011/US-n/Sk, FEAT-011/BR-n, FEAT-011/NFR-x or FEAT-011/ADR-nnnn");
            return;
        }

        if (tag.StartsWith("FEAT-007/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(@"^FEAT-007/US-[1-7]/S\d+$", "FEAT-007 tags are FEAT-007/US-n/Sk");
            return;
        }

        var scenario = ScenarioTag().Match(tag);
        if (!scenario.Success)
        {
            tag.ShouldMatch(@"^FEAT-005/(BR-\d+|NFR-[A-Za-z]+)$", "only FEAT-005 tags exist: FEAT-005/US-n/Sk, FEAT-005/BR-n or FEAT-005/NFR-x");
            return;
        }

        var story = int.Parse(scenario.Groups["story"].Value, CultureInfo.InvariantCulture);
        var number = int.Parse(scenario.Groups["scenario"].Value, CultureInfo.InvariantCulture);
        _scenarioCounts.ShouldContainKey(story, tag);
        number.ShouldBeInRange(1, _scenarioCounts[story], tag);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    public void StoryCounts_AreTheFiftyFiveScenariosOfTheStories()
    {
        AllScenarios().Count.ShouldBe(55);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    public void Tags_Used_AreScenariosOfTheStoryOrNamedRulesAndNeverOutOfRange()
    {
        foreach (var tag in AllTags().Distinct())
        {
            ValidateTag(tag);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    public void Scenarios_ThisPrMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _requiredHere.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    public void Feat034Us1_EveryMainScenarioHasAtLeastOneTaggedTest()
    {
        // FEAT-034 has 13 scenarios; the other test assembly covers the rest (page vs. endpoint, handler and window).
        string[] scenarios = ["S2", "S3", "S4", "S6", "S7", "S9", "S10", "S11", "S12", "S13"];
        var tags = AllTags().ToHashSet();

        scenarios.Select(scenario => $"FEAT-034/US-1/{scenario}").Where(tag => !tags.Contains(tag)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    public void Feat040_MainCoversTheProtectionScenarios_AndTheRestIsAuthsOrWebsOrManual()
    {
        // Main's part (T1): US-1 S1 (nothing found = unused), S6 (listings, contact requests, verified flag: keep, lock, failure) and
        // S10 (authorization of the internal route). US-1 S2-S5, S7-S9 and US-2 to US-6 belong to Auth and Web. Manual only (LocalDB, 9.2
        // steps 4 and 5): the real per-user lock and the SQL of the three reads.
        string[] scenarios = ["S1", "S6", "S10"];
        var tags = AllTags().ToHashSet();

        scenarios.Select(scenario => $"FEAT-040/US-1/{scenario}").Where(tag => !tags.Contains(tag)).ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    [InlineData("FEAT-040/US-1/S10")]
    [InlineData("FEAT-040/US-6/S1")]
    [InlineData("FEAT-040/BR-3")]
    public void Feat040_Validation_AcceptsScenariosOfTheStory(string tag)
    {
        Should.NotThrow(() => ValidateTag(tag));
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    [InlineData("FEAT-040/US-1/S11")]
    [InlineData("FEAT-040/US-6/S2")]
    [InlineData("FEAT-040/US-7/S1")]
    [InlineData("FEAT-040/US-3/S0")]
    public void Feat040_Validation_RejectsScenariosThatDoNotExist(string tag)
    {
        Should.Throw<Exception>(() => ValidateTag(tag));
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    public void Feat008Us5_EveryMainScenarioHasAtLeastOneTaggedTest()
    {
        // S2 (the publish form has no contact options) is a Web scenario; the other seven are Main's.
        string[] mainScenarios = ["S1", "S3", "S4", "S5", "S6", "S7", "S8"];
        var tags = AllTags().ToHashSet();

        mainScenarios.Select(scenario => $"FEAT-008/US-5/{scenario}").Where(tag => !tags.Contains(tag)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    public void RequiredAndPending_AreDisjointAndTogetherAreEveryScenarioOfTheFeature()
    {
        var all = AllScenarios();

        _requiredHere.Intersect(_pending).ShouldBeEmpty();
        _requiredHere.Intersect(_superseded).ShouldBeEmpty();
        _requiredHere.Concat(_pending).Concat(_superseded).OrderBy(x => x, StringComparer.Ordinal)
            .ShouldBe(all.OrderBy(x => x, StringComparer.Ordinal));
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    [InlineData("FEAT-005/US-1/S9")]
    [InlineData("FEAT-005/US-2/S8")]
    [InlineData("FEAT-008/US-5/S9")]
    [InlineData("FEAT-005/US-9/S1")]
    [InlineData("FEAT-005/US-1/S0")]
    [InlineData("FEAT-004/US-1/S1")]
    [InlineData("US-1/S1")]
    [InlineData("FEAT-005/X")]
    public void Validation_RejectsOutOfRangeAndForeignTags(string tag)
    {
        Should.Throw<ShouldAssertException>(() => ValidateTag(tag));
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    [InlineData("FEAT-005/US-1/S8")]
    [InlineData("FEAT-005/US-3/S9")]
    [InlineData("FEAT-005/US-7/S9")]
    [InlineData("FEAT-005/US-8/S4")]
    [InlineData("FEAT-008/US-5/S8")]
    [InlineData("FEAT-005/BR-12")]
    [InlineData("FEAT-005/NFR-Security")]
    public void Validation_AcceptsScenariosOfTheStories(string tag)
    {
        Should.NotThrow(() => ValidateTag(tag));
    }
}
