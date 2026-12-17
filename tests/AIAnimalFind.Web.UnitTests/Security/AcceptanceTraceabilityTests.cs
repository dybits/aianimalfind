using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace AIAnimalFind.Web.UnitTests.Security;

/// <summary>
/// Keeps the <c>[Trait("AC", ...)]</c> tags honest, because QA builds the traceability from them: every tag points at a
/// scenario that exists in the FEAT-004 or FEAT-005 story, and every scenario that unit tests are supposed to cover has a tagged
/// test. Tags carry the feature (<c>FEAT-004/US-1/S2</c>, <c>FEAT-005/US-3/S9</c>); only these two prefixes are accepted here.
/// <para>
/// FEAT-004. Manual only (no unit test): US-1/S7 (the double-submit guard is JavaScript; a bUnit test still asserts the
/// <c>data-</c> hook and is tagged, so the scenario is listed as covered). US-3 and US-8/S6 are covered by the server side
/// (endpoint, client, mapper, button markup) and by hygiene tests of <c>google-signin.js</c>; the script's behaviour (GIS, the
/// fresh verifier per attempt) is a manual check. The JavaScript itself, real browser cookies and CSP enforcement, multi-tab
/// refresh against real Auth, real Google and the keyboard and screen-reader pass are manual checks of Sessions WA and WB.
/// </para>
/// <para>
/// FEAT-005. <c>_feature005RequiredHere</c> are the scenarios whose Web part exists in this PR; <c>_feature005Pending</c>
/// are the ones whose Web part arrives in a later PR, and <c>_feature005NotWeb</c> have no Web part at all (the Main API
/// alone covers them). Each PR shrinks the pending set; PR 4 emptied it.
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

    // FEAT-005: 55 scenarios.
    private static readonly Dictionary<int, int> _feature005ScenarioCounts = new()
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

    // FEAT-008: scenarios per story of 01-story.md (US-1 11, US-2 5, US-3 6, US-4 12, US-5 8).
    private static readonly Dictionary<int, int> _feature008ScenarioCounts = new()
    {
        [1] = 11,
        [2] = 5,
        [3] = 6,
        [4] = 12,
        [5] = 8,
    };

    // The scenarios whose Web part exists after PR 4 of FEAT-008: all of US-1 to US-4 (the picker, where the found animal is now) and
    // US-5 (private contacts) except S4, S7 and S8, which are Main only (the endpoint, the migration, the rate limits).
    private static readonly string[] _feature008RequiredHere =
    [
        .. Enumerable.Range(1, 11).Select(number => $"FEAT-008/US-1/S{number}"),
        .. Enumerable.Range(1, 5).Select(number => $"FEAT-008/US-2/S{number}"),
        .. Enumerable.Range(1, 6).Select(number => $"FEAT-008/US-3/S{number}"),
        .. Enumerable.Range(1, 12).Select(number => $"FEAT-008/US-4/S{number}"),
        "FEAT-008/US-5/S1", "FEAT-008/US-5/S2", "FEAT-008/US-5/S3", "FEAT-008/US-5/S5", "FEAT-008/US-5/S6",
    ];

    // FEAT-008 US-5 scenarios with no Web part: the endpoint is gone (S4), the data migration (S7), the rate limits (S8).
    private static readonly string[] _feature008NotWeb = ["FEAT-008/US-5/S4", "FEAT-008/US-5/S7", "FEAT-008/US-5/S8"];

    private static readonly string[] _feature005RequiredHere =
    [
        "FEAT-005/US-1/S1", "FEAT-005/US-1/S2", "FEAT-005/US-1/S3", "FEAT-005/US-1/S4", "FEAT-005/US-1/S5", "FEAT-005/US-1/S7", "FEAT-005/US-1/S8",
        "FEAT-005/US-3/S1", "FEAT-005/US-3/S2", "FEAT-005/US-3/S3", "FEAT-005/US-3/S4", "FEAT-005/US-3/S5", "FEAT-005/US-3/S6", "FEAT-005/US-3/S7", "FEAT-005/US-3/S8",
        "FEAT-005/US-3/S9",
        "FEAT-005/US-4/S1", "FEAT-005/US-4/S2", "FEAT-005/US-4/S3", "FEAT-005/US-4/S4", "FEAT-005/US-4/S5", "FEAT-005/US-4/S6", "FEAT-005/US-4/S7", "FEAT-005/US-4/S8",
        "FEAT-005/US-5/S1", "FEAT-005/US-5/S2", "FEAT-005/US-5/S3", "FEAT-005/US-5/S4",
        "FEAT-005/US-5/S5",
        "FEAT-005/US-6/S1", "FEAT-005/US-6/S2", "FEAT-005/US-6/S3", "FEAT-005/US-6/S4", "FEAT-005/US-6/S5",
        "FEAT-005/US-7/S1", "FEAT-005/US-7/S2", "FEAT-005/US-7/S3", "FEAT-005/US-7/S4", "FEAT-005/US-7/S5", "FEAT-005/US-7/S6", "FEAT-005/US-7/S7", "FEAT-005/US-7/S8",
        "FEAT-005/US-8/S1", "FEAT-005/US-8/S2", "FEAT-005/US-8/S3",
    ];

    // FEAT-005 US-2/S1 to S6 (the contact consent and its display) are superseded by FEAT-008 US-5 (ADR-0020): the feature is gone and its
    // tests were deleted; FEAT-008/US-5 tags replace them.
    private static readonly string[] _feature005Superseded =
    [
        "FEAT-005/US-2/S1", "FEAT-005/US-2/S2", "FEAT-005/US-2/S3", "FEAT-005/US-2/S4", "FEAT-005/US-2/S5", "FEAT-005/US-2/S6",
    ];

    // Nothing is pending: PR 4 completed the Web part.
    private static readonly string[] _feature005Pending = [];

    // No Web part: US-1/S6 (EXIF removal is a Main concern), US-2/S7 (API shapes), US-7/S9 (Main re-checks roles), US-8/S4 (API 401).
    private static readonly string[] _feature005NotWeb =
    [
        "FEAT-005/US-1/S6", "FEAT-005/US-2/S7", "FEAT-005/US-7/S9", "FEAT-005/US-8/S4",
    ];

    private static List<string> AllScenarios() =>
    [
        .. _scenarioCounts.SelectMany(story => Enumerable.Range(1, story.Value).Select(number => $"FEAT-004/US-{story.Key}/S{number}")),
    ];

    private static List<string> AllFeature005Scenarios() =>
    [
        .. _feature005ScenarioCounts.SelectMany(story => Enumerable.Range(1, story.Value).Select(number => $"FEAT-005/US-{story.Key}/S{number}")),
    ];

    private static List<string> AllTags() =>
    [
        .. typeof(AcceptanceTraceabilityTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .SelectMany(method => method.GetCustomAttributes<TraitAttribute>())
            .Where(trait => trait.Name == "AC")
            .Select(trait => trait.Value),
    ];

    // FEAT-009: US-1 13 scenarios, US-2 3 scenarios (01-story.md).
    private static readonly Dictionary<int, int> _feature009ScenarioCounts = new()
    {
        [1] = 13,
        [2] = 3,
    };

    // FEAT-010 (01-story.md): US-1 6 scenarios, US-2 8, US-3 5, US-4 3.
    private static readonly Dictionary<int, int> _feature010ScenarioCounts = new()
    {
        [1] = 6,
        [2] = 8,
        [3] = 5,
        [4] = 3,
    };

    // FEAT-010 scenarios whose Web part has at least one unit test (US-1 all six, the last-Admin view, the "deleted user" staff views, US-4 all three).
    private static readonly string[] _feature010CoveredHere =
    [
        "FEAT-010/US-1/S1", "FEAT-010/US-1/S2", "FEAT-010/US-1/S3", "FEAT-010/US-1/S4", "FEAT-010/US-1/S5", "FEAT-010/US-1/S6",
        "FEAT-010/US-2/S3", "FEAT-010/US-2/S4",
        "FEAT-010/US-3/S1", "FEAT-010/US-3/S3",
        "FEAT-010/US-4/S1", "FEAT-010/US-4/S2", "FEAT-010/US-4/S3",
    ];

    // FEAT-012 (01-story.md): US-1 12 scenarios, US-2 2. The Web part is the spam-folder sentence and the "What is kept" item (US-1/S12).
    private static readonly Dictionary<int, int> _feature012ScenarioCounts = new()
    {
        [1] = 12,
        [2] = 2,
    };

    private static readonly string[] _feature012CoveredHere = ["FEAT-012/US-1/S12"];

    [GeneratedRegex(@"^FEAT-012/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex Feature012ScenarioTag();

    // FEAT-013 (01-story.md): US-1 6 scenarios, US-2 6, US-3 6, US-4 7, US-5 2. The Web part: the register flow messages (US-1), the verify page (US-2),
    // the resend page (US-3), the banner and the contact pages (US-4).
    private static readonly Dictionary<int, int> _feature013ScenarioCounts = new()
    {
        [1] = 6,
        [2] = 6,
        [3] = 6,
        [4] = 7,
        [5] = 2,
    };

    // FEAT-013 scenarios whose Web part has at least one unit test. Not here: US-1/S4 to S6 and US-5 (Auth only).
    private static readonly string[] _feature013CoveredHere =
    [
        "FEAT-013/US-1/S1", "FEAT-013/US-1/S2", "FEAT-013/US-1/S3",
        "FEAT-013/US-2/S1", "FEAT-013/US-2/S2", "FEAT-013/US-2/S3", "FEAT-013/US-2/S4", "FEAT-013/US-2/S5", "FEAT-013/US-2/S6",
        "FEAT-013/US-3/S1", "FEAT-013/US-3/S2", "FEAT-013/US-3/S3", "FEAT-013/US-3/S4", "FEAT-013/US-3/S5", "FEAT-013/US-3/S6",
        "FEAT-013/US-4/S1", "FEAT-013/US-4/S2", "FEAT-013/US-4/S3", "FEAT-013/US-4/S4", "FEAT-013/US-4/S5", "FEAT-013/US-4/S6",
    ];

    [GeneratedRegex(@"^FEAT-013/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex Feature013ScenarioTag();

    [GeneratedRegex(@"^FEAT-010/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex Feature010ScenarioTag();

    // FEAT-011 (01-story.md): US-1 13 scenarios, US-2 10, US-3 1, US-4 3.
    private static readonly Dictionary<int, int> _feature011ScenarioCounts = new()
    {
        [1] = 13,
        [2] = 10,
        [3] = 1,
        [4] = 3,
    };

    // FEAT-011 scenarios whose Web part has at least one unit test: US-1 all 13, US-2 all but "reopened" (a Main rule: a cancelled request never revives).
    private static readonly string[] _feature011CoveredHere =
    [
        "FEAT-011/US-1/S1", "FEAT-011/US-1/S2", "FEAT-011/US-1/S3", "FEAT-011/US-1/S4", "FEAT-011/US-1/S5", "FEAT-011/US-1/S6", "FEAT-011/US-1/S7",
        "FEAT-011/US-1/S8", "FEAT-011/US-1/S9", "FEAT-011/US-1/S10", "FEAT-011/US-1/S11", "FEAT-011/US-1/S12", "FEAT-011/US-1/S13",
        "FEAT-011/US-2/S1", "FEAT-011/US-2/S2", "FEAT-011/US-2/S3", "FEAT-011/US-2/S4", "FEAT-011/US-2/S5", "FEAT-011/US-2/S6", "FEAT-011/US-2/S7",
        "FEAT-011/US-2/S9", "FEAT-011/US-2/S10",
    ];

    [GeneratedRegex(@"^FEAT-011/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex Feature011ScenarioTag();

    [GeneratedRegex(@"^FEAT-009/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex Feature009ScenarioTag();

    [GeneratedRegex(@"^FEAT-004/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex ScenarioTag();

    [GeneratedRegex(@"^FEAT-008/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex Feature008ScenarioTag();

    [GeneratedRegex(@"^FEAT-005/US-(?<story>\d+)/S(?<scenario>\d+)$")]
    private static partial Regex Feature005ScenarioTag();

    // FEAT-014 (site design, docs/design/03-page-specs.md): the unit of traceability is the build slice, tagged FEAT-014/S<n> (S9b is the animated dog).
    // A slice appears here once it is built, and then needs at least one tagged test.
    private static readonly string[] _feature014BuiltSlices = ["FEAT-014/S1", "FEAT-014/S2", "FEAT-014/S3", "FEAT-014/S4", "FEAT-014/S5", "FEAT-014/S6", "FEAT-014/S7", "FEAT-014/S8", "FEAT-014/S9", "FEAT-014/S10", "FEAT-014/S11", "FEAT-014/S12", "FEAT-014/S9b"];

    [GeneratedRegex(@"^FEAT-014/(S([1-9]|1[0-3])b?|NFR-[A-Za-z]+)$")]
    private static partial Regex Feature014Tag();

    // FEAT-015 (privacy page): story scenarios FEAT-015/US-n/Sk (3 stories), the decisions FEAT-015/Q-A and Q-B, business rules and named rules.
    [GeneratedRegex(@"^FEAT-015/(US-[1-3]/S\d+|Q-[AB]|BR-[1-6]|NFR-[A-Za-z]+)$")]
    private static partial Regex Feature015Tag();

    private static void ValidateTag(string tag)
    {
        if (tag.StartsWith("FEAT-030/", StringComparison.Ordinal))
        {
            // FEAT-030 (01-story.md): US-1 9, US-2 2, US-3 2 scenarios.
            tag.ShouldMatch(
                @"^FEAT-030/(US-1/S[1-9]|US-2/S[1-2]|US-3/S[1-2]|BR-\d+|NFR-[A-Za-z]+|SEC-030-[0-9]+)$",
                "FEAT-030 tags are FEAT-030/US-n/Sk (US-1 S1-9, US-2 S1-2, US-3 S1-2), FEAT-030/BR-n or FEAT-030/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-032/", StringComparison.Ordinal))
        {
            // FEAT-032 (01-story.md): US-1, US-2 and US-3 with up to twelve scenarios each.
            tag.ShouldMatch(@"^FEAT-032/(US-[1-3](/S([1-9]|1[0-2]))?|BR-\d+|NFR-[A-Za-z]+)$", "FEAT-032 tags are FEAT-032/US-n/Sk, FEAT-032/BR-n or FEAT-032/NFR-x");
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

        if (tag.StartsWith("FEAT-028/", StringComparison.Ordinal))
        {
            // FEAT-028 (01-story.md): US-1 7, US-2 7, US-3 7, US-4 3 and US-6 5 scenarios have Web parts.
            tag.ShouldMatch(
                @"^FEAT-028/(US-1/S[1-7]|US-2/S[1-7]|US-3/S[1-7]|US-4/S[1-3]|US-6/S[1-5]|BR-\d+|NFR-[A-Za-z]+)$",
                "FEAT-028 tags are FEAT-028/US-n/Sk, FEAT-028/BR-n or FEAT-028/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-025/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(
                @"^FEAT-025/(US-[1-5](/S\d+)?|BR-\d+|NFR-[A-Za-z]+|T\d+)$",
                "FEAT-025 tags are FEAT-025/US-n(/Sk), FEAT-025/BR-n, FEAT-025/NFR-x or FEAT-025/Tn");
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

        if (tag.StartsWith("FEAT-015/", StringComparison.Ordinal))
        {
            Feature015Tag().IsMatch(tag).ShouldBeTrue("FEAT-015 tags are FEAT-015/US-n/Sk, FEAT-015/Q-A, Q-B, BR-n or NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-014/", StringComparison.Ordinal))
        {
            Feature014Tag().IsMatch(tag).ShouldBeTrue("FEAT-014 tags are FEAT-014/S<n> (n 1 to 13, S9b) or FEAT-014/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-013/", StringComparison.Ordinal))
        {
            ValidateTag(tag, Feature013ScenarioTag(), @"^FEAT-013/(BR-\d+|NFR-[A-Za-z]+)$", _feature013ScenarioCounts);
            return;
        }

        if (tag.StartsWith("FEAT-012/", StringComparison.Ordinal))
        {
            ValidateTag(tag, Feature012ScenarioTag(), @"^FEAT-012/(BR-\d+|NFR-[A-Za-z]+)$", _feature012ScenarioCounts);
            return;
        }

        if (tag.StartsWith("FEAT-011/", StringComparison.Ordinal))
        {
            ValidateTag(tag, Feature011ScenarioTag(), @"^FEAT-011/(BR-\d+|NFR-[A-Za-z]+)$", _feature011ScenarioCounts);
            return;
        }

        if (tag.StartsWith("FEAT-010/", StringComparison.Ordinal))
        {
            ValidateTag(tag, Feature010ScenarioTag(), @"^FEAT-010/(BR-\d+|NFR-[A-Za-z]+)$", _feature010ScenarioCounts);
            return;
        }

        if (tag.StartsWith("FEAT-009/", StringComparison.Ordinal))
        {
            ValidateTag(tag, Feature009ScenarioTag(), @"^FEAT-009/(BR-\d+|NFR-[A-Za-z]+)$", _feature009ScenarioCounts);
            return;
        }

        if (tag.StartsWith("FEAT-008/", StringComparison.Ordinal))
        {
            ValidateTag(tag, Feature008ScenarioTag(), @"^FEAT-008/(BR-\d+|NFR-[A-Za-z]+)$", _feature008ScenarioCounts);
            return;
        }

        if (tag.StartsWith("FEAT-039/", StringComparison.Ordinal))
        {
            // FEAT-039 (01-story.md as amended by 02-architecture.md): five user stories; the tests are tagged with the story, a decision (D1-D8) or a named rule.
            tag.ShouldMatch(
                @"^FEAT-039/(US-[1-5](/S\d+)?|D[1-8]|BR-\d+|NFR-[A-Za-z]+)$",
                "FEAT-039 tags are FEAT-039/US-n (n 1-5), FEAT-039/US-n/Sk, FEAT-039/Dn, FEAT-039/BR-n or FEAT-039/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-040/", StringComparison.Ordinal))
        {
            // FEAT-040 (01-story.md as amended by 02-architecture.md section 12): US-1 10, US-2 5, US-3 9, US-4 4, US-5 4 scenarios; US-6 has S1 only (the admin list is dropped, D8).
            tag.ShouldMatch(
                @"^FEAT-040/(US-1/S([1-9]|10)|US-2/S[1-5]|US-3/S[1-9]|US-4/S[1-4]|US-5/S[1-4]|US-6/S1|BR-\d+|NFR-[A-Za-z]+)$",
                "FEAT-040 tags are FEAT-040/US-n/Sk within the counts of the story, FEAT-040/BR-n or FEAT-040/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-038/", StringComparison.Ordinal))
        {
            // FEAT-038 (01-story.md): four user stories; the tests are tagged with the story.
            tag.ShouldMatch(
                @"^FEAT-038/(US-[1-4](/S\d+)?|BR-\d+|NFR-[A-Za-z]+)$",
                "FEAT-038 tags are FEAT-038/US-n (n 1-4), FEAT-038/US-n/Sk, FEAT-038/BR-n or FEAT-038/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-037/", StringComparison.Ordinal))
        {
            // FEAT-037 (01-story.md): three user stories; the tests are tagged with the story.
            tag.ShouldMatch(
                @"^FEAT-037/(US-[1-3](/S\d+)?|BR-\d+|NFR-[A-Za-z]+)$",
                "FEAT-037 tags are FEAT-037/US-n (n 1-3), FEAT-037/US-n/Sk, FEAT-037/BR-n or FEAT-037/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-036/", StringComparison.Ordinal))
        {
            // FEAT-036 (01-story.md): two user stories; the tests are tagged with the story.
            tag.ShouldMatch(
                @"^FEAT-036/(US-[1-2](/S\d+)?|BR-\d+|NFR-[A-Za-z]+)$",
                "FEAT-036 tags are FEAT-036/US-n (n 1-2), FEAT-036/US-n/Sk, FEAT-036/BR-n or FEAT-036/NFR-x");
            return;
        }

        if (tag.StartsWith("FEAT-035/", StringComparison.Ordinal))
        {
            // FEAT-035 (01-story.md): six user stories; the tests are tagged with the story (and a scenario when one is meant).
            tag.ShouldMatch(
                @"^FEAT-035/(US-[1-6](/S\d+)?|BR-\d+|NFR-[A-Za-z]+)$",
                "FEAT-035 tags are FEAT-035/US-n (n 1-6), FEAT-035/US-n/Sk, FEAT-035/BR-n or FEAT-035/NFR-x");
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

        if (tag.StartsWith("FEAT-033/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(@"^FEAT-033/US-[1-2]/S\d+$", "FEAT-033 tags are FEAT-033/US-n/Sk");
            return;
        }

        if (tag.StartsWith("FEAT-006/", StringComparison.Ordinal))
        {
            tag.ShouldMatch(@"^FEAT-006/US-[1-3]/S\d+$", "FEAT-006 tags are FEAT-006/US-n/Sk");
            return;
        }

        if (tag.StartsWith("FEAT-005/", StringComparison.Ordinal))
        {
            ValidateTag(tag, Feature005ScenarioTag(), @"^FEAT-005/(BR-\d+|NFR-[A-Za-z]+)$", _feature005ScenarioCounts);
            return;
        }

        ValidateTag(tag, ScenarioTag(), @"^FEAT-004/(BR-\d+|NFR-[A-Za-z]+)$", _scenarioCounts);
    }

    private static void ValidateTag(string tag, Regex scenarioTag, string rulePattern, Dictionary<int, int> counts)
    {
        var scenario = scenarioTag.Match(tag);
        if (!scenario.Success)
        {
            tag.ShouldMatch(rulePattern, "only FEAT-004 and FEAT-005 tags exist: FEAT-nnn/US-n/Sk, FEAT-nnn/BR-n or FEAT-nnn/NFR-x");
            return;
        }

        var story = int.Parse(scenario.Groups["story"].Value, CultureInfo.InvariantCulture);
        var number = int.Parse(scenario.Groups["scenario"].Value, CultureInfo.InvariantCulture);
        counts.ShouldContainKey(story, tag);
        number.ShouldBeInRange(1, counts[story], tag);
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
    [Trait("AC", "FEAT-011/NFR-Traceability")]
    public void Feature011Scenarios_ThatWebTestsMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _feature011CoveredHere.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Traceability")]
    public void Feature010Scenarios_ThatWebTestsMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _feature010CoveredHere.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-012/NFR-Traceability")]
    public void Feature012Scenarios_ThatWebTestsMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _feature012CoveredHere.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-Traceability")]
    public void Feature013Scenarios_ThatWebTestsMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _feature013CoveredHere.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/NFR-Traceability")]
    public void Feature014Slices_ThatAreBuilt_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _feature014BuiltSlices.Where(slice => !tags.Contains(slice)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("FEAT-014/S14")]
    [InlineData("FEAT-014/S0")]
    [InlineData("FEAT-014/US-1/S1")]
    [InlineData("FEAT-014/S9c")]
    public void Feature014Validation_RejectsUnknownTags(string tag)
    {
        Should.Throw<ShouldAssertException>(() => ValidateTag(tag));
    }

    [Theory]
    [InlineData("FEAT-014/S1")]
    [InlineData("FEAT-014/S9b")]
    [InlineData("FEAT-014/S13")]
    [InlineData("FEAT-014/NFR-Accessibility")]
    public void Feature014Validation_AcceptsSlicesAndNamedRules(string tag)
    {
        Should.NotThrow(() => ValidateTag(tag));
    }

    [Theory]
    [InlineData("FEAT-013/US-1/S7")]
    [InlineData("FEAT-013/US-4/S8")]
    [InlineData("FEAT-013/US-6/S1")]
    public void Feature013Validation_RejectsOutOfRangeTags(string tag)
    {
        Should.Throw<ShouldAssertException>(() => ValidateTag(tag));
    }

    [Theory]
    [InlineData("FEAT-012/US-1/S13")]
    [InlineData("FEAT-012/US-2/S3")]
    [InlineData("FEAT-012/US-3/S1")]
    public void Feature012Validation_RejectsOutOfRangeTags(string tag)
    {
        Should.Throw<ShouldAssertException>(() => ValidateTag(tag));
    }

    [Fact]
    [Trait("AC", "FEAT-004/NFR-Traceability")]
    public void Scenarios_ThatUnitTestsMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();
        var required = AllScenarios();

        required.Count.ShouldBe(58);
        required.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Traceability")]
    public void Feature008Scenarios_ThisPrMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _feature008RequiredHere.Length.ShouldBe(39);
        _feature008RequiredHere.Intersect(_feature008NotWeb).ShouldBeEmpty();
        _feature008RequiredHere.Length.ShouldBe(_feature008ScenarioCounts.Values.Sum() - _feature008NotWeb.Length);
        _feature008RequiredHere.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Traceability")]
    public void Feature008StoryCounts_AreTheFortyTwoScenariosOfTheStories()
    {
        _feature008ScenarioCounts.Values.Sum().ShouldBe(42);
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Traceability")]
    [InlineData("FEAT-008/US-1/S12")]
    [InlineData("FEAT-008/US-2/S6")]
    [InlineData("FEAT-008/US-6/S1")]
    [InlineData("FEAT-008/US-1/S0")]
    [InlineData("FEAT-008/X")]
    public void Feature008Validation_RejectsOutOfRangeTags(string tag)
    {
        Should.Throw<ShouldAssertException>(() => ValidateTag(tag));
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    public void Feat034Us1_EveryWebScenarioHasAtLeastOneTaggedTest()
    {
        // FEAT-034 has 13 scenarios; the other test assembly covers the rest (page vs. endpoint, handler and window).
        string[] scenarios = ["S1", "S4", "S5", "S8", "S11", "S12", "S13"];
        var tags = AllTags().ToHashSet();

        scenarios.Select(scenario => $"FEAT-034/US-1/{scenario}").Where(tag => !tags.Contains(tag)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    public void Feature005StoryCounts_AreTheFiftyFiveScenariosOfTheStories()
    {
        AllFeature005Scenarios().Count.ShouldBe(55);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    public void Feature005Scenarios_ThisPrMustCover_EachHaveAtLeastOneTaggedTest()
    {
        var tags = AllTags().ToHashSet();

        _feature005RequiredHere.Where(scenario => !tags.Contains(scenario)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    public void Feat040_TheWebScenariosHaveATaggedTest()
    {
        // Web's part (T4): US-3 S1-S7 and S9 (S8, "Auth not available", is shown by the old claim and the missing value tests under S8 too), US-4 S1, S3, S4.
        // Manual only: the look at 360 px, keyboard and forced colours (9.2 step 2).
        string[] required = ["FEAT-040/US-3/S1", "FEAT-040/US-3/S2", "FEAT-040/US-3/S3", "FEAT-040/US-3/S4", "FEAT-040/US-3/S5", "FEAT-040/US-3/S6",
            "FEAT-040/US-3/S7", "FEAT-040/US-3/S8", "FEAT-040/US-3/S9", "FEAT-040/US-4/S1", "FEAT-040/US-4/S4"];
        var tags = typeof(AcceptanceTraceabilityTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
            .SelectMany(method => System.Reflection.CustomAttributeExtensions.GetCustomAttributes<TraitAttribute>(method))
            .Where(trait => trait.Name == "AC").Select(trait => trait.Value).ToHashSet();

        required.Where(tag => !tags.Contains(tag)).ShouldBeEmpty();
        Should.Throw<Exception>(() => ValidateTag("FEAT-040/US-6/S2"));
        Should.Throw<Exception>(() => ValidateTag("FEAT-040/US-3/S10"));
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Traceability")]
    public void Feature005RequiredPendingAndNotWeb_AreDisjointAndTogetherAreEveryScenario()
    {
        _feature005RequiredHere.Intersect(_feature005Pending).ShouldBeEmpty();
        _feature005RequiredHere.Intersect(_feature005NotWeb).ShouldBeEmpty();
        _feature005Pending.Intersect(_feature005NotWeb).ShouldBeEmpty();
        _feature005RequiredHere.Intersect(_feature005Superseded).ShouldBeEmpty();

        _feature005RequiredHere.Concat(_feature005Pending).Concat(_feature005NotWeb).Concat(_feature005Superseded).OrderBy(x => x, StringComparer.Ordinal)
            .ShouldBe(AllFeature005Scenarios().OrderBy(x => x, StringComparer.Ordinal));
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
    [InlineData("FEAT-005/US-1/S9")]
    [InlineData("FEAT-005/US-9/S1")]
    [InlineData("FEAT-005/X")]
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
    [InlineData("FEAT-005/US-1/S8")]
    [InlineData("FEAT-005/US-7/S9")]
    [InlineData("FEAT-005/BR-4")]
    public void Validation_AcceptsScenariosOfTheStories(string tag)
    {
        Should.NotThrow(() => ValidateTag(tag));
    }
}
