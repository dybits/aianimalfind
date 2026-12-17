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
/// <para>
/// FEAT-040 added sentences to exactly three sections (the automatic deletion of accounts that are never verified, 02-architecture section 7). The 13 other
/// sections keep their hash (<see cref="UntouchedThirteenHash"/>, taken on this branch before the page was edited); for each of the three, the new text
/// with the named insertions taken out and the one changed phrase restored hashes to the hash of the old text, and the new words are present word for word.
/// Nothing else of those three may change.
/// </para>
/// </summary>
public sealed partial class PrivacySectionTextPinTests : WebTestContext
{
    /// <summary>The hash of the 13 sections that FEAT-040 did not touch (the same function as the old single pin, over those 13 sorted by title).</summary>
    private const string UntouchedThirteenHash = "BCA3B6D4B68EFF02C40D7EE4C050B3E0BF2D5F82AB5993E6FECA592DB127B4E9";

    // The old text of each of the three named sections, as a hash of the section alone (title and collapsed text), taken before the page was edited.
    private const string OldAccountHash = "F3A8CA596BD5FFFED29C095D1DE1CD5A93177ECA58E78F678A52659DA1EA5B35";
    private const string OldRetentionHash = "90BCB06607B9223B4AC2194FDB43BF419F285A207DACBF434F141B63CBBA498D";
    private const string OldDeletingHash = "3B520BAE2D4D1EDC42DF76EFD4B5FED397641AABAAF1C81C3CFD1CB0439ED8C7";

    private const string AccountTitle = "What we store about your account";
    private const string RetentionTitle = "How long we keep data";
    private const string DeletingTitle = "Deleting your account";

    // The new words of FEAT-040 for the shipped period of 7 days (the test fixture says 7, as appsettings.json does).
    private const string AccountInsertion = "If you do not confirm it within 7 days, the account is deleted (see \"How long we keep data\"). ";
    private const string RetentionPhrase = " and accounts whose e-mail address is never verified";
    private const string RetentionParagraph = "An account registered with a password is deleted automatically when its e-mail address is not verified within 7 days after registering. Accounts that already existed when this rule started get 7 days from that start. The exact time is shown on your account page; the deletion can happen some days later, never earlier. Asking for a new link does not extend the time. Not affected: accounts with a verified address, accounts with a Google sign-in, staff accounts, and accounts that have a listing or a contact request.";
    private const string DeletingInsertion = "The automatic deletion of an account that was never verified removes the same data and keeps the same records, but no confirmation e-mail is sent. ";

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
    public void SectionTexts_ThirteenAreWordForWordTheOnesBeforeTheRedesign()
    {
        var cut = Render<Privacy>(p => p.AddCascadingValue(State(Anonymous())));

        var sections = Sections(cut.Nodes);

        sections.ShouldAllBe(s => s.Text.Length > 0);
        var untouched = sections.Where(s => s.Title is not (AccountTitle or RetentionTitle or DeletingTitle)).ToList();
        untouched.Count.ShouldBe(13);
        var hash = Hash(untouched);
        hash.ShouldBe(UntouchedThirteenHash, $"(actual {hash}) a sentence of an untouched Privacy section changed; the redesign may regroup and relink but never reword");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S3")]
    public void SectionTexts_TheThreeNamedSectionsOnlyGotTheFeat040Words()
    {
        var cut = Render<Privacy>(p => p.AddCascadingValue(State(Anonymous())));
        var sections = Sections(cut.Nodes);

        var account = sections.Single(s => s.Title == AccountTitle);
        account.Text.ShouldContain(AccountInsertion);
        Hash([(account.Title, account.Text.Replace(AccountInsertion, string.Empty, StringComparison.Ordinal))]).ShouldBe(OldAccountHash);

        var retention = sections.Single(s => s.Title == RetentionTitle);
        retention.Text.ShouldContain("nothing expires by itself except closed listings" + RetentionPhrase + ". Closing a listing");
        retention.Text.ShouldEndWith(" " + RetentionParagraph);
        var restored = retention.Text.Replace(RetentionPhrase, string.Empty, StringComparison.Ordinal).Replace(" " + RetentionParagraph, string.Empty, StringComparison.Ordinal);
        Hash([(retention.Title, restored)]).ShouldBe(OldRetentionHash);

        var deleting = sections.Single(s => s.Title == DeletingTitle);
        deleting.Text.ShouldContain(DeletingInsertion);
        Hash([(deleting.Title, deleting.Text.Replace(DeletingInsertion, string.Empty, StringComparison.Ordinal))]).ShouldBe(OldDeletingHash);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S4")]
    public void WhenTheRuleIsNotTold_TheThreeSectionsAreTheOldText()
    {
        SetRemovalPeriod(0);
        var cut = Render<Privacy>(p => p.AddCascadingValue(State(Anonymous())));
        var sections = Sections(cut.Nodes);

        Hash(sections.Where(s => s.Title == AccountTitle)).ShouldBe(OldAccountHash);
        Hash(sections.Where(s => s.Title == RetentionTitle)).ShouldBe(OldRetentionHash);
        Hash(sections.Where(s => s.Title == DeletingTitle)).ShouldBe(OldDeletingHash);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S4")]
    public void TheNumberOfDays_FollowsTheSetting()
    {
        SetRemovalPeriod(5);
        var cut = Render<Privacy>(p => p.AddCascadingValue(State(Anonymous())));

        var text = string.Join(' ', Sections(cut.Nodes).Where(s => s.Title is AccountTitle or RetentionTitle).Select(s => s.Text));

        text.ShouldContain("within 5 days, the account is deleted");
        text.ShouldContain("not verified within 5 days after registering");
        text.ShouldContain("get 5 days from that start");
        text.ShouldNotContain("7 days, the account");
    }
}
