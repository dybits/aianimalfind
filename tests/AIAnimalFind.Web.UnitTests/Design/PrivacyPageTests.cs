using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.UnitTests.TestSupport;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Bunit;
using Microsoft.AspNetCore.Authorization;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-015: the privacy page /privacy (text from 01-story.md section 9), its guards and the "Last updated" revision list.</summary>
public sealed partial class PrivacyPageTests : WebTestContext
{
    private const string AiHeading = "Planned: AI photo matching (not running yet)";
    private const string Contact = "20220547@student.ehu.lt";

    // Append-only. One entry per change of the page text: (the date written on the page, the hash of the text, see ContentHash).
    // To change a sentence: edit the page, set Privacy.LastUpdated to today, then append (today, new hash) here. The failing test prints the hash.
    private static readonly (DateOnly Date, string Hash)[] _revisions =
    [
        (new DateOnly(2026, 11, 4), "E5A498168071BF492F45EC26481DC619E9541EB1AA0CA04B3A9B58BB4EAF613E"),
        // Same day: corrected before publication (QA D1, D2): retention and e-mail address wording.
        (new DateOnly(2026, 11, 4), "AB871B9100F62FF5E92306DA1FDECE7113A67E4F3F2C5D691286BC49909CBFD0"),
        // Same day, still before publication (security SEC-015-01 to 04): single delete, logs, both-sides agreement, place text.
        (new DateOnly(2026, 11, 4), "1799432B003102FDD702E2D712EC6281093574F8848FA193EA4ECF25895C8475"),
        // FEAT-021: one sentence in "Logs and abuse protection" about the 30-day technical performance records (no IP address, account or typed text).
        (new DateOnly(2026, 11, 28), "D7B91588A15C496B474AFCD000B3F46DAD89974DC5E5436FDD57327F8A2595CE"),
        // Same day, before publication (FEAT-021 security I3): e-mail or account name, and forms or searches.
        (new DateOnly(2026, 11, 28), "025C24A9255BFD732CFAE57DD0B07D3993607D14C6F551A292DDFC75920045B0"),
    ];

    private IRenderedComponent<Privacy> Page(bool signedIn = false) =>
        Render<Privacy>(p => p.AddCascadingValue(State(signedIn ? User() : Anonymous())));

    private static string Collapse(string s) => WhitespaceRun().Replace(s, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRun();

    [GeneratedRegex(@"\bAI\b|artificial|embedding|Anthropic|OpenAI|Voyage|vector|Claude", RegexOptions.IgnoreCase)]
    private static partial Regex AiWords();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailAddress();

    // ---- the revision guard (its helper is tested below so the guard cannot rot)

    /// <summary>
    /// The text of the page without the date, with the text nodes joined by one space and all white space collapsed
    /// (so CRLF or LF, indentation, wrapping and tag edges never change it), followed by the sorted link targets.
    /// </summary>
    internal static string NormalisedContent(IEnumerable<INode> nodes)
    {
        var text = new StringBuilder();
        var hrefs = new List<string>();
        foreach (var node in nodes)
        {
            Walk(node, text, hrefs);
        }

        hrefs.Sort(StringComparer.Ordinal);
        return Collapse(text.ToString()) + "\n" + string.Join("\n", hrefs);
    }

    private static void Walk(INode node, StringBuilder text, List<string> hrefs)
    {
        if (node is IElement element)
        {
            if (element.HasAttribute("data-last-updated"))
            {
                return;
            }

            if (element.GetAttribute("href") is { } href)
            {
                hrefs.Add(href);
            }
        }
        else if (node.NodeType == NodeType.Text)
        {
            text.Append(node.TextContent).Append(' ');
        }

        foreach (var child in node.ChildNodes)
        {
            Walk(child, text, hrefs);
        }
    }

    internal static string ContentHash(IEnumerable<INode> nodes) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(NormalisedContent(nodes))));

    private static string HashOf(string html) => ContentHash(new HtmlParser().ParseDocument("<body>" + html + "</body>").Body!.ChildNodes);

    [Fact]
    [Trait("AC", "FEAT-015/BR-6")]
    public void Revisions_TheLastEntryIsTheCurrentTextAndTheDateOnThePage_DatesNeverGoBack()
    {
        var cut = Page();
        var hash = ContentHash(cut.Nodes);
        var last = _revisions[^1];

        hash.ShouldBe(last.Hash, $"Privacy text changed: append ({DateOnly.FromDateTime(DateTime.Today):yyyy-MM-dd}, \"{hash}\") to _revisions and set Privacy.LastUpdated to that date.");
        Privacy.LastUpdated.ShouldBe(last.Date, "The date on the page must be the date of the last revision.");
        cut.Find("[data-last-updated]").TextContent.ShouldBe(last.Date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture));
        for (var i = 1; i < _revisions.Length; i++)
        {
            _revisions[i].Date.ShouldBeGreaterThanOrEqualTo(_revisions[i - 1].Date, "revision dates never go back");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-015/BR-6")]
    public void LogsSection_NamesTheThirtyDayPerformanceRecords_WithoutIpAccountOrTypedText()
    {
        var section = Collapse(Page().Find("h2:contains('Logs and abuse protection') + p").TextContent);

        section.ShouldContain("technical performance records for 30 days");
        section.ShouldContain("without your IP address, your e-mail or account name, or anything you typed into forms or searches");
    }

    [Fact]
    [Trait("AC", "FEAT-015/BR-6")]
    public void ContentHash_IgnoresLineEndingsIndentationAndTagEdges_ButNotWordsOrLinks()
    {
        var lf = HashOf("<p>Hello world, <a href=\"mailto:a@b.c\">mail</a> us.</p>\n<ul>\n<li>one</li>\n</ul>");
        var crlf = HashOf("<p>Hello\r\n   world,\r\n <a href=\"mailto:a@b.c\">mail</a>\r\n us.</p>\r\n<ul>\r\n    <li>one</li>\r\n</ul>");
        lf.ShouldBe(crlf);

        // A tag between two words without white space in the source still separates them, whatever the markup layout is.
        HashOf("<p>one<strong>two</strong></p>").ShouldBe(HashOf("<p>one\n  <strong>two</strong>\n</p>"));

        HashOf("<p>Hello world</p>").ShouldNotBe(HashOf("<p>Hello worlds</p>"));
        HashOf("<p><a href=\"mailto:a@b.c\">x</a></p>").ShouldNotBe(HashOf("<p><a href=\"mailto:d@e.f\">x</a></p>"));
        HashOf("<p>Updated <span data-last-updated>1 May</span></p>").ShouldBe(HashOf("<p>Updated <span data-last-updated>2 June</span></p>"));
    }

    // ---- US-1

    [Fact]
    [Trait("AC", "FEAT-015/US-1/S1")]
    public void Page_HasOneH1AndTheSectionsOfTheStoryInOrder_AndTheDateAndTheLegalLine()
    {
        var cut = Page();

        cut.FindAll("h1").Select(h => h.TextContent).ShouldBe(["Privacy"]);
        cut.FindAll("h2").Select(h => h.TextContent).ShouldBe(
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
            AiHeading,
            "Changes",
        ]);
        cut.FindAll("h3, h4, h5, h6").ShouldBeEmpty();
        Collapse(cut.Find("h1 + p").TextContent).ShouldStartWith("Last updated: 28 November 2026. This page explains what AIAnimalFind does with your data. It is information, not legal advice.");
        cut.Find("[data-last-updated]").TextContent.ShouldBe("28 November 2026");
    }

    [Fact]
    [Trait("AC", "FEAT-015/US-1/S1")]
    public void Page_HasTheTitleOfTheStory()
    {
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Pages", "Privacy.razor")).ShouldContain("<PageTitle>Privacy - AIAnimalFind</PageTitle>");
    }

    [Fact]
    [Trait("AC", "FEAT-015/US-1/S2")]
    public void Page_SignedInAndSignedOut_GiveTheSameText()
    {
        Collapse(Page(signedIn: true).Markup).ShouldBe(Collapse(Page(signedIn: false).Markup));
    }

    [Fact]
    [Trait("AC", "FEAT-015/US-1/S2")]
    public void Page_IsAnonymousByAttribute_AndHasTheRoute()
    {
        typeof(Privacy).GetCustomAttributes<AllowAnonymousAttribute>().ShouldHaveSingleItem();
        typeof(Privacy).GetCustomAttributes<AuthorizeAttribute>().ShouldBeEmpty();
        typeof(Privacy).GetCustomAttributes<Microsoft.AspNetCore.Components.RouteAttribute>().Select(r => r.Template).ShouldBe(["/privacy"]);
    }

    [Fact]
    [Trait("AC", "FEAT-015/US-1/S4")]
    public void AiSection_OpensWithNothingIsSentToday_AndNoAiWordAppearsAnywhereElse()
    {
        var cut = Page();
        var nodes = cut.Nodes.OfType<IElement>().ToList();
        var start = nodes.FindIndex(n => n is IElement { LocalName: "h2" } h && h.TextContent == AiHeading);
        var end = nodes.FindIndex(start + 1, n => n is IElement { LocalName: "h2" });
        start.ShouldBeGreaterThan(0);

        nodes[start + 1].TextContent.ShouldStartWith("No photo or listing is sent to any AI service today");
        nodes[start + 1].TextContent.ShouldContain("Nothing on this site analyses your photos or compares listings with artificial intelligence now.");

        var outside = string.Join(" ", nodes.Take(start).Concat(nodes.Skip(end)).Select(n => n.TextContent));
        AiWords().Matches(outside).Select(m => m.Value).ShouldBeEmpty("AI is described only in its own section (BR-4)");
        AiWords().IsMatch(string.Join(" ", nodes[start..end].Select(n => n.TextContent))).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-015/US-1/S4")]
    public void AiSection_BulletsAreInTheFutureTense_AndSayNothingAboutProviderRetention()
    {
        var cut = Page();
        var heading = cut.FindAll("h2").Single(h => h.TextContent == AiHeading);
        var bullets = new List<string>();
        for (var node = heading.NextElementSibling; node is not null && node.LocalName != "h2"; node = node.NextElementSibling)
        {
            bullets.AddRange(node.QuerySelectorAll("li").Select(li => li.TextContent));
        }

        bullets.Count.ShouldBe(7);
        foreach (var bullet in bullets.Take(6))
        {
            bullet.ShouldMatch(@"\b(would|could)\b", "each planned point is in the future tense");
        }

        bullets[6].ShouldBe("How long Anthropic and Microsoft keep the data they receive is not confirmed yet, so we state nothing about it here.");
        cut.Markup.ShouldNotContain("no training", Case.Insensitive);
        cut.Markup.ShouldNotContain("not used to train", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-015/US-1/S6")]
    public void Page_HasNoPlaceholder_TheOperatorAndContactAreThere_AndNoOtherAddress()
    {
        var cut = Page();
        var text = string.Join(" ", cut.Nodes.Select(n => n.TextContent));

        text.ShouldNotContain("[");
        text.ShouldNotContain("]");
        text.ShouldContain("AIAnimalFind is run by Dzianis Lukashevich. You can write to us at " + Contact + ".");
        EmailAddress().Matches(cut.Markup).Select(m => m.Value).Distinct().ShouldBe([Contact], "only the operator address, never the geocoding contact");
        cut.FindAll("a").Select(a => a.GetAttribute("href")).ShouldBe([$"mailto:{Contact}", $"mailto:{Contact}"]);
        cut.Markup.ShouldNotContain("Geocoding", Case.Insensitive);
        cut.Markup.ShouldNotContain("nominatim", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-015/US-1/S7")]
    public void Page_LoadsAndLinksToNothing_AndLeadsToNoStaffOrPersonalPage()
    {
        var cut = Page();

        foreach (var selector in new[] { "img", "script", "iframe", "form", "input", "button", "link", "object", "embed", "svg", "[style]", "[onclick]" })
        {
            cut.FindAll(selector).ShouldBeEmpty(selector);
        }

        var hrefs = cut.FindAll("[href], [src]").Select(e => e.GetAttribute("href") ?? e.GetAttribute("src")!).ToList();
        hrefs.ShouldAllBe(h => h.StartsWith("mailto:", StringComparison.Ordinal));
        foreach (var forbidden in new[] { "http:", "https:", "/admin", "/my", "/account", "/listings" })
        {
            cut.Markup.ShouldNotContain("href=\"" + forbidden, Case.Insensitive);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-015/BR-2")]
    public void Page_MakesNoComplianceOrSecurityClaim_AndNeverSaysAuthor()
    {
        var text = Collapse(string.Join(" ", Page().Nodes.Select(n => n.TextContent)));

        foreach (var word in new[] { "GDPR", "compliant", "compliance", "certified", "certification", "secure", "security", "safe", "never shared with anyone" })
        {
            text.ShouldNotContain(word, Case.Insensitive);
        }

        text.ShouldNotContain("author", Case.Insensitive);
        text.ShouldContain("It is information, not legal advice.");
    }

    [Fact]
    [Trait("AC", "FEAT-015/BR-4")]
    public void Page_SaysMicrosoftAzureOnly_NoRegionAndNoLogPeriod_AndNoSenderDomain()
    {
        var text = Collapse(string.Join(" ", Page().Nodes.Select(n => n.TextContent)));

        text.ShouldContain("Microsoft Azure: our data is stored on Microsoft Azure, and our e-mails are sent through it.");
        foreach (var region in new[] { "Sweden", "West Europe", "North Europe", "Germany", "region", "swedencentral", "westeurope" })
        {
            text.ShouldNotContain(region, Case.Insensitive);
        }

        text.ShouldNotContain("logs are kept", Case.Insensitive);
        text.ShouldNotContain("days in the log", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-015/BR-5")]
    public void Page_IsPlainAscii_SoTheHashIsTheSameOnEveryMachine()
    {
        Page().Markup.All(c => c < 128).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-015/US-1/S3")]
    public void Page_StatesThePointsThatMatterMostExactlyAsStoryTableSaysThem()
    {
        var text = Collapse(string.Join(" ", Page().Nodes.Select(n => n.TextContent)));

        text.ShouldContain("They cannot see your e-mail address, the exact location or the chip number.");
        text.ShouldContain("Staff (Moderators and Admins) can also see the exact location, the chip number and your account e-mail address, and the e-mail addresses of people who reported a listing.");
        text.ShouldContain("Deleting a single listing hides it at once and deletes its photos; its details, including the exact point and chip number, stay in our database, hidden, until you delete your account.");
        text.ShouldContain("We use two cookies of our own, both needed for the site to work, and no others");
        text.ShouldContain("Backups can keep copies for up to 7 days.");
        text.ShouldContain("nothing expires by itself");
    }
}
