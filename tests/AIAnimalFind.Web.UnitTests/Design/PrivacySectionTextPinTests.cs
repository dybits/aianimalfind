using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.UnitTests.TestSupport;
using AngleSharp.Dom;
using Bunit;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>
/// FEAT-037 T2: proof that the 16 sections of /privacy keep their words when the page is regrouped. The revision hash of
/// <see cref="PrivacyPageTests"/> cannot show it (order, links and the new facts change it), so this test hashes, per section,
/// the title and the white-space-collapsed text of its content, sorted by title. Written before the redesign; the constant must
/// stay the same afterwards. If a redesign needs another constant, the redesign changed a sentence.
/// </summary>
public sealed partial class PrivacySectionTextPinTests : WebTestContext
{
    private const string PinnedHash = "A47BA297A1E7ACAA5EAFC186CBB8B532DE1987817F460D1B78755735C9D3D831";

    private static readonly string[] _titles =
    [
        "Who runs this site",
        "What we store about your account",
        "What you publish in a listing",
        "What other people can see",
        "Location",
        "Photos",
        "Contact between users",
        "E-mails we send",
        "Cookies",
        "Outside services",
        "Logs and abuse protection",
        "Reports and moderation",
        "How long we keep data",
        "Deleting your account",
        "AI photo matching",
        "Changes",
    ];

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRun();

    private static string Collapse(string text) => WhitespaceRun().Replace(text, " ").Trim();

    /// <summary>
    /// Title and collapsed text of each section: the nodes of the content div of every <c>details</c> (the page after FEAT-037 T5). Before T5 the same
    /// text was the siblings between one <c>h2</c> and the next, and the constant below was taken from that page; the text of a node is picked the same way.
    /// </summary>
    private static List<(string Title, string Text)> Sections(IEnumerable<INode> nodes)
    {
        var sections = new List<(string Title, string Text)>();
        foreach (var details in nodes.OfType<IElement>().SelectMany(node => node.QuerySelectorAll("details.pv-section")))
        {
            var text = new StringBuilder();
            foreach (var node in details.QuerySelector("div.pv-text")!.ChildNodes)
            {
                text.Append(node.TextContent).Append(' ');
            }

            sections.Add((Collapse(details.QuerySelector("summary h3")!.TextContent), Collapse(text.ToString())));
        }

        return sections;
    }

    private static string Hash(IEnumerable<(string Title, string Text)> sections) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join("\n", sections.OrderBy(s => s.Title, StringComparer.Ordinal).Select(s => s.Title + "\n" + s.Text)))));

    [Fact]
    [Trait("AC", "FEAT-037/US-3")]
    public void Sections_AreTheSixteenTitlesOfTheStory()
    {
        var cut = Render<Privacy>(p => p.AddCascadingValue(State(Anonymous())));

        Sections(cut.Nodes).Select(s => s.Title).ShouldBe(_titles, ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-3")]
    public void SectionTexts_AreWordForWordTheOnesBeforeTheRedesign()
    {
        var cut = Render<Privacy>(p => p.AddCascadingValue(State(Anonymous())));

        var sections = Sections(cut.Nodes);

        sections.ShouldAllBe(s => s.Text.Length > 0);
        var hash = Hash(sections);
        hash.ShouldBe(PinnedHash, $"(actual {hash}) a sentence of a Privacy section changed; the redesign may regroup and relink but never reword");
    }
}
