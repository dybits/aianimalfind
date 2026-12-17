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
    private const string AiHeading = "AI photo matching";

    /// <summary>FEAT-025: the only two sentences outside the AI section that name AI (the stored e-mail choice and the AI-match e-mail).</summary>
    private static readonly string[] _matchEmailPointers =
    [
        "We also store your choice about AI-match e-mails (see \"E-mails we send\"); it is on until you switch it off.",
        "Very likely match suggested by the AI: sent to the owners of the two listings, at most 3 a day for each person. You can switch it off in your account or with the link in the e-mail.",
        // FEAT-026: "Deleting your account" points at the AI section for the 24-hour erasure of the AI data.
        "the AI data of your listings (normally within 24 hours, see \"AI photo matching\")",
        // FEAT-037: the third fact of "In short" says an AI service reads the photo, as the AI section does.
        "An AI service (Anthropic) then reads the photo and the details you wrote about the animal to suggest matches.",
    ];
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
        // AI photo matching is live: the "Planned" section rewritten to what happens now (FEAT-007/016/017/022), pointer in "Outside services".
        (new DateOnly(2026, 11, 30), "269D9D252C13082CCC8CFD61128A4E0CBB2EE79E6A54BE20C7C0FB19880A4A39"),
        // FEAT-025: the two match e-mails in "E-mails we send", the stored e-mail choice, the ledger in "How long we keep data", and the AI section no longer says nobody is contacted.
        (new DateOnly(2026, 11, 30), "8214C3BD45284E3399C67472FD2F21284FCC1AED2CEAC2B3989CEF6F12292704"),
        // FEAT-026: account erasure reaches the AI data: the "does not yet delete" bullet (and its mailto) replaced by the 24-hour promise, and "Deleting your account" names the AI data.
        (new DateOnly(2026, 12, 1), "D3D3FA96203A89095F9BB477D05FD8F9CEC275D7F31790C0F14FB1DC465E8448"),
        // Same day (FEAT-026 security SEC-F26-03): the 24-hour promise is "normally"; if one of our services is down, as soon as it runs again.
        (new DateOnly(2026, 12, 1), "A5BFE379E1AD3B27F608959ECE31E36C5B16D21A358F186539B8A19525CEB439"),
        // FEAT-028 revision 1: a deleted listing is purged within 24 hours (no more "stays hidden"), report comments go with it, publishing needs a verified address.
        (new DateOnly(2026, 12, 2), "5D5937A65579EB8EC2DFD22F704AA22E0BC556E01145980FABEC238650A32637"),
        // FEAT-028 security fix (SEC-F28-02, SEC-F28-04): moderators' own records (who, when, why) are kept, not "ids only"; the 48-hour creation record is named.
        (new DateOnly(2026, 12, 2), "9B2E4C0066B4CE81828B4694445FEB3AB7614E8E17D31F0977B792631FFC8A09"),
        // FEAT-028 revision 2 (retention): closed listings are deleted automatically after six months, the warning e-mail, reopening, removed listings; the warning is listed in "E-mails we send".
        (new DateOnly(2026, 12, 2), "3EA174768D15774AA8B17F00AC50C191DFEEF35AA1201D7EE88393FED3C4BAF3"),
        // FEAT-029 revision 3: "this is my pet" sends a contact request worded as a match; the match e-mail; which matches you confirmed or hid are kept with the listing; erasure lists the confirmations.
        (new DateOnly(2026, 12, 5), "5AA7773B8DA8776AB2F9A91D234586320D58ED9128EA3DFA34EE4751269D6D3E"),
        // FEAT-032: the AI section says the score is lowered when the AI is confident that the colour or the size clearly differs.
        (new DateOnly(2026, 12, 7), "777095EB2528CD39018372C8EE7F92AD7900D382A4C59416357CC1A0B9233AB4"),
        // FEAT-035: the page of a listing shows a read-only map, so OpenStreetMap is also loaded by reading a listing (sentence in "Outside services").
        (new DateOnly(2026, 12, 16), "A81B5E568B0357CC698943B2BE077C22E84BEA9C04DBA365F01661ADC186C2F5"),
        // FEAT-037: the page is regrouped into four topics with closed sections and links between them, and an "In short" block of four facts is new. No sentence of a section changed (PrivacySectionTextPinTests).
        (new DateOnly(2026, 12, 16), "E612488CA067B6C380B672307D11460C69B70A8B799D98DE383662887BD1D396"),
        // FEAT-040: accounts whose e-mail address is never verified are deleted automatically after N days (three sections: "What we store about your account", "How long we keep data", "Deleting your account").
        (new DateOnly(2026, 12, 17), "C5418ECDA4FEBA115D5CA77878AB3A77BEC6F69388E4B8ACE403463A81BEF67D"),
    ];

    private IRenderedComponent<Privacy> Page(bool signedIn = false) =>
        Render<Privacy>(p => p.AddCascadingValue(State(signedIn ? User() : Anonymous())));

    /// <summary>The element number <paramref name="index"/> inside the content of the section with this title (the old "h2 + p + ul" siblings).</summary>
    private static IElement Kid(IRenderedComponent<Privacy> cut, string title, int index) =>
        cut.FindAll("details.pv-section").Single(d => d.QuerySelector("summary h3")!.TextContent == title).QuerySelector("div.pv-text")!.Children[index];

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
        var section = Collapse(Kid(Page(), "Logs and abuse protection", 0).TextContent);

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
        cut.FindAll("h2").Select(h => h.TextContent).ShouldBe(["In short", "About this site", "Your listings", "Contact and e-mails", "How long and what stays"]);
        cut.FindAll("h3").Select(h => h.TextContent).ShouldBe(
        [
            "Who runs this site",
            "What we store about your account",
            "Cookies",
            "Outside services",
            "What you publish in a listing",
            "What other people can see",
            "Location",
            "Photos",
            AiHeading,
            "Contact between users",
            "E-mails we send",
            "How long we keep data",
            "Deleting your account",
            "Logs and abuse protection",
            "Reports and moderation",
            "Changes",
        ]);
        cut.FindAll("h4, h5, h6").ShouldBeEmpty();
        Collapse(cut.Find("h1 + p").TextContent).ShouldStartWith("Last updated: 17 December 2026. This page explains what AIAnimalFind does with your data. It is information, not legal advice.");
        cut.Find("[data-last-updated]").TextContent.ShouldBe("17 December 2026");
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
    public void AiSection_SaysItRunsNow_AndAiWordsAppearOnlyThereAndInTheOutsideServicesPointer()
    {
        var cut = Page();
        var ai = cut.FindAll("details.pv-section").Single(d => d.QuerySelector("summary h3")!.TextContent == AiHeading);
        var aiContent = ai.QuerySelector("div.pv-text")!.Children;

        // AI matching runs (live since FEAT-007/016/022): the page no longer says it is planned.
        aiContent[0].TextContent.ShouldStartWith("The site uses artificial intelligence to suggest possible matches between lost and found listings.");
        cut.Markup.ShouldNotContain("not running yet", Case.Insensitive);
        cut.Markup.ShouldNotContain("Planned", Case.Insensitive);

        // Outside the AI section only the one pointer in "Outside services" names the providers (BR-4 as revised 2026-11-30).
        const string pointer = "Anthropic and Microsoft Azure OpenAI: for AI photo matching, see that section below.";
        Kid(cut, "Outside services", 0).QuerySelectorAll("li").Select(li => li.TextContent).ShouldContain(pointer);
        var outside = cut.Find("div.pv-page").TextContent.Replace(ai.TextContent, string.Empty, StringComparison.Ordinal).Replace(pointer, string.Empty, StringComparison.Ordinal);

        // FEAT-025: the two sentences about the AI-match e-mail choice and e-mail, and the erasure pointer (FEAT-026), are the only other places that name AI ("What we store about your account", "E-mails we send").
        foreach (var allowed in _matchEmailPointers)
        {
            outside = outside.Replace(allowed, string.Empty, StringComparison.Ordinal);
        }

        AiWords().Matches(outside).Select(m => m.Value).ShouldBeEmpty("AI is described only in its own section (BR-4)");
        AiWords().IsMatch(ai.TextContent).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-015/US-1/S4")]
    public void AiSection_NamesWhatIsSentAndNeverSent_WhoSeesMatches_Deletion_AndSaysNothingAboutProviderRetention()
    {
        var cut = Page();
        var bullets = Kid(cut, AiHeading, 1).QuerySelectorAll("li").Select(li => Collapse(li.TextContent)).ToList();

        bullets.Count.ShouldBe(10);
        foreach (var bullet in bullets)
        {
            bullet.ShouldNotMatch(@"\bwould\b", "the section describes what happens now, not a plan");
        }

        // Matches ListingStateDocumentBuilder / ADR-0026: the title, place text, chip number, location and account are never in the state document.
        bullets.ShouldContain("Separately, the species you chose and what you wrote as the description, breed, colour, size and collar are sent to Anthropic as text, so the model can pick out facts about the animal. Before that, e-mail addresses, phone numbers, links and @names are removed from the text. The title, the place text, the chip number, the location, your name, your e-mail address and your account are never sent.");
        // GET /api/listings/{id}/matches is the owner only; staff have their own endpoint.
        bullets.ShouldContain(b => b.StartsWith("The suggested matches of a listing are shown only to the person who published it, on that listing's page, and to staff.", StringComparison.Ordinal));
        // AiListing.Retention (30 days) and the tombstone purge.
        bullets.ShouldContain("When a listing is closed or removed, its AI data is hidden at once and deleted 30 days later. When you delete a listing, its AI data is normally deleted within 24 hours (as soon as our services run again if one is down).");
        // FEAT-026 / ADR-0038: account erasure reaches AiAnalysis (24 hours); the page says so and no longer asks users to write to us.
        bullets.ShouldContain("When you delete your account, the AI data of all your listings (the findings, the cleaned copy of your text, the vector and the match suggestions, including where your listings appeared in other people's suggestions) is normally deleted within 24 hours after your listings are erased; if one of our services is down, as soon as it runs again.");
        bullets.ShouldNotContain(b => b.Contains("does not yet delete", StringComparison.OrdinalIgnoreCase));
        bullets.ShouldNotContain(b => b.Contains("mailto", StringComparison.OrdinalIgnoreCase) || b.Contains("Write to us", StringComparison.OrdinalIgnoreCase), "no manual removal by e-mail any more");

        bullets[^1].ShouldBe("How long Anthropic and Microsoft keep the data they receive is set by their own terms, so we state nothing about it here.");
        cut.Markup.ShouldNotContain("Voyage", Case.Insensitive);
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
        cut.FindAll("a").Select(a => a.GetAttribute("href")!).Where(h => h.StartsWith("mailto:", StringComparison.Ordinal)).ShouldBe([$"mailto:{Contact}", $"mailto:{Contact}", $"mailto:{Contact}"]);
        cut.Markup.ShouldNotContain("Geocoding", Case.Insensitive);
        cut.Markup.ShouldNotContain("nominatim", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-015/US-1/S7")]
    public void Page_LoadsAndLinksToNothing_AndLeadsToNoStaffOrPersonalPage()
    {
        var cut = Page();

        foreach (var selector in new[] { "img", "script", "iframe", "form", "input", "button", "link", "object", "embed", "[style]", "[onclick]" })
        {
            cut.FindAll(selector).ShouldBeEmpty(selector);
        }

        // FEAT-037: the page links to nothing but the operator's address, its own sections (#id) and the icon sprite inside decorative svg.
        var ids = cut.FindAll("div.pv-text").Select(e => e.Id!).ToList();
        var hrefs = cut.FindAll("[href], [src]").Select(e => e.GetAttribute("href") ?? e.GetAttribute("src")!).ToList();
        foreach (var href in hrefs)
        {
            var allowed = href.StartsWith("mailto:", StringComparison.Ordinal)
                || href.StartsWith("/img/icons.svg#i-", StringComparison.Ordinal)
                || (href.StartsWith('#') && ids.Contains(href.Substring(1)));
            allowed.ShouldBeTrue(href);
        }

        cut.FindAll("svg").ShouldAllBe(svg => svg.GetAttribute("aria-hidden") == "true");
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
        text.ShouldContain("Deleting a single listing hides it at once and cannot be undone: its details, including the exact point and chip number, its photos and the matching data about it are deleted, normally within 24 hours (at most 30 days if one of our services is down; it finishes by itself as soon as the service runs again).");
        text.ShouldNotContain("stay in our database, hidden, until you delete your account");
        text.ShouldContain("We use two cookies of our own, both needed for the site to work, and no others");
        text.ShouldContain("Backups can keep copies for up to 7 days.");
        text.ShouldContain("nothing expires by itself");
    }

    // ---- FEAT-025: the match e-mails

    [Fact]
    [Trait("AC", "FEAT-025/US-5")]
    public void EmailsSection_NamesBothMatchEmails_TheThreeADayLimit_TheSwitchAndWhoGetsThem()
    {
        var cut = Page();
        var items = Kid(cut, "E-mails we send", 1).QuerySelectorAll("li").Select(li => Collapse(li.TextContent)).ToList();

        items.Count.ShouldBe(2);
        items[0].ShouldContain("Possible match by microchip number");
        items[0].ShouldContain("sent to the owner of each of the two listings");
        items[0].ShouldContain("You always get it while your listing is active; it cannot be switched off.");
        items[1].ShouldContain("Very likely match suggested by the AI");
        items[1].ShouldContain("at most 3 a day for each person");
        items[1].ShouldContain("You can switch it off in your account or with the link in the e-mail.");
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-5")]
    public void EmailsSection_PromisesNoAddressNameExactLocationOrChipNumber_AndThatTheOtherPersonIsNeverTold()
    {
        var text = Collapse(Kid(Page(), "E-mails we send", 2).TextContent);

        text.ShouldBe("Both match e-mails contain only your listing's title, the other listing's type, species and approximate area, and a link; never the other person's address, name, exact location or chip number, and the other person is never told who you are.");
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-5")]
    public void AccountAndRetentionSections_NameTheStoredChoiceAndTheLedger()
    {
        var account = Collapse(Kid(Page(), "What we store about your account", 0).TextContent);
        var retention = Collapse(Kid(Page(), "How long we keep data", 0).TextContent);

        account.ShouldContain("your choice about AI-match e-mails");
        retention.ShouldContain("Which match e-mails were sent for which listings (listing and account ids only, no text) is kept while the listing exists and is deleted with it or with your account.");
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-5")]
    public void AiSection_NoLongerSaysNobodyIsContacted_AndPointsToTheEmails()
    {
        var text = Collapse(string.Join(" ", Kid(Page(), AiHeading, 1).QuerySelectorAll("li").Select(li => li.TextContent)));

        text.ShouldNotContain("nobody is contacted automatically");
        text.ShouldContain("Nothing is changed automatically; for very likely matches each listing owner gets a notice by e-mail about their own listing (see \"E-mails we send\"), and nobody is told who the other person is.");
    }

    // ---- FEAT-028 revision 2: automatic deletion of closed listings

    [Fact]
    [Trait("AC", "FEAT-028/US-4/S1")]
    public void HowLongWeKeepData_StatesTheSixMonths_TheWarning_TheReopenAndTheRemovedRule()
    {
        var text = Collapse(Kid(Page(), "How long we keep data", 0).TextContent);

        text.ShouldContain("a listing that has been closed for six months is deleted automatically");
        text.ShouldContain("About seven days before, we send one warning e-mail to your verified address");
        text.ShouldContain("without a verified address no e-mail is sent and the date is shown on the listing page");
        text.ShouldContain("Reopening a closed listing restarts the six months.");
        text.ShouldContain("A listing a moderator removed is not deleted automatically while it is removed");
        text.ShouldContain("never earlier than seven days after the restore");
        text.ShouldNotContain("Closing a listing hides it from the public but keeps it.");
        text.ShouldNotContain("stay in our database, hidden, until you delete your account");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-4/S1")]
    public void EmailsSection_ListsTheWarning_ItCannotBeSwitchedOff_AndHasNoUnsubscribe()
    {
        var cut = Page();
        var intro = Collapse(Kid(cut, "E-mails we send", 0).TextContent);
        var warning = Collapse(Kid(cut, "E-mails we send", 3).TextContent);

        intro.ShouldContain("one warning before a closed listing is deleted");
        warning.ShouldContain("about seven days before a closed listing is deleted automatically");
        warning.ShouldContain("It cannot be switched off and has no unsubscribe link");
        warning.ShouldContain("If your address is not verified, no e-mail is sent; the deletion date is shown on the listing page instead.");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-4/S3")]
    public void TheRetentionText_IsTheSameForASignedInAndAnAnonymousVisitor()
    {
        Collapse(Page(signedIn: true).Markup).ShouldBe(Collapse(Page(signedIn: false).Markup));
    }

    // ---- FEAT-029 revision 3: confirming a match

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Privacy")]
    public void ContactSection_SaysAMatchConfirmationSendsTheSameKindOfRequest_ShowingOnlyTheListing()
    {
        var text = Collapse(Kid(Page(), "Contact between users", 0).TextContent);

        text.ShouldContain("On a match card you can also say \"this is my pet\" or \"this is the pet I found\": that sends the same kind of request, worded as a match.");
        text.ShouldContain("The other person is shown your listing and nothing else about you, and nothing is shared unless they accept.");
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Privacy")]
    public void EmailsSection_ListsTheMatchRequestMail_WithoutNamingTheSender()
    {
        var text = Collapse(Kid(Page(), "E-mails we send", 0).TextContent);

        text.ShouldContain("\"someone marked your listing as a match\" (neither names the sender)");
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Privacy")]
    public void RetentionSection_SaysWhichMatchesYouConfirmedOrHidAreKeptWithTheListing_AndOnlyCounted()
    {
        var text = Collapse(Kid(Page(), "How long we keep data", 0).TextContent);

        text.ShouldContain("which matches you confirmed (\"this is my pet\") or marked as \"not the same animal\": only the listing ids and a time are kept, while the listing exists, and they are used only to count how well matching works.");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-4/S1")]
    public void DeletingYourAccount_ListsYourMatchConfirmations()
    {
        Collapse(Kid(Page(), "Deleting your account", 0).TextContent).ShouldContain("your contact requests and your match confirmations.");
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Privacy")]
    public void EarlierRevisions_AreKept_AndTheFeat029RevisionIsOnDecemberFifth()
    {
        _revisions.Length.ShouldBeGreaterThanOrEqualTo(14);
        _revisions[^6].Date.ShouldBe(new DateOnly(2026, 12, 2));
        _revisions[^5].Date.ShouldBe(new DateOnly(2026, 12, 5));
        _revisions[^5].Hash.ShouldBe("5AA7773B8DA8776AB2F9A91D234586320D58ED9128EA3DFA34EE4751269D6D3E");
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S1")]
    public void AiSection_SaysTheScoreIsLoweredWhenTheColourOrSizeClearlyDiffers_AndTheDateIsDecemberSeventh()
    {
        var text = Collapse(Page().Find("li:contains('We compare lost with found listings')").TextContent);

        text.ShouldContain("The score is lowered when the AI is confident that the colour or the size of the two animals clearly differs");
        text.ShouldContain("\"Different colour\" or \"Different size\"");
        _revisions[^4].Date.ShouldBe(new DateOnly(2026, 12, 7));
        Privacy.LastUpdated.ShouldBe(new DateOnly(2026, 12, 17));
    }
    // ---- FEAT-037: closed sections, links between them, the "In short" block

    private static readonly string[] _linkedIds = ["ai-matching", "emails", "photos", "retention", "services"];

    private static readonly string[] _sectionIds =
        ["who", "account", "cookies", "services", "publish", "visible", "location", "photos", "ai-matching", "contact", "emails", "retention", "deleting", "logs", "reports", "changes"];

    [Fact]
    [Trait("AC", "FEAT-037/US-3")]
    public void Sections_AreSixteenClosedDetails_WithPinnedIds_OnTheContentNotOnDetailsOrSummary_AndNoNameAttribute()
    {
        var cut = Page();

        var details = cut.FindAll("details");
        details.Count.ShouldBe(16);
        details.ShouldAllBe(d => !d.HasAttribute("open"), "every section is closed at first");
        details.ShouldAllBe(d => !d.HasAttribute("name"), "no name attribute, so several sections can be open");
        details.ShouldAllBe(d => !d.HasAttribute("id") && !d.QuerySelector("summary")!.HasAttribute("id"));
        cut.FindAll("details > div.pv-text").Select(d => d.Id!).ShouldBe(_sectionIds);
        cut.FindAll("[id]").Select(e => e.Id!).GroupBy(id => id).ShouldAllBe(g => g.Count() == 1, "ids are unique");
        cut.FindAll("details > summary").ShouldAllBe(summary => summary.Children.Count(c => c.LocalName == "h3") == 1);
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-3")]
    public void EveryHashLink_HasATarget_AndTheCrossReferencesPointToTheNamedSection()
    {
        var cut = Page();

        var links = cut.FindAll("a[href^='#']").Select(a => (Href: a.GetAttribute("href")![1..], Text: a.TextContent)).ToList();
        links.ShouldNotBeEmpty();
        links.Select(l => l.Href).ShouldBeSubsetOf(_sectionIds);
        links.Select(l => l.Href).Distinct().Order().ShouldBe(_linkedIds);
        links.Where(l => l.Href == "emails").ShouldAllBe(l => l.Text == "E-mails we send");
        links.Where(l => l.Href == "retention").ShouldAllBe(l => l.Text == "How long we keep data");
        links.Where(l => l.Href == "photos").ShouldAllBe(l => l.Text == "Photos");
        links.Where(l => l.Href == "ai-matching").Select(l => l.Text).ShouldBeSubsetOf(["AI photo matching", "that section"]);
        links.Single(l => l.Href == "services").Text.ShouldBe("below");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-3")]
    public void InShort_HasTheFourFactsWordForWord_AndTheQuestionsLine()
    {
        var cut = Page();

        var block = cut.Find("section.night-case.pv-short");
        block.QuerySelector("h2")!.TextContent.ShouldBe("In short");
        block.QuerySelectorAll("li").Select(li => (Collapse(li.QuerySelector("strong")!.TextContent), Collapse(li.QuerySelector("span")!.TextContent))).ShouldBe(
        [
            ("Your e-mail is not public", "Another user gets your address only if you both agree; our staff can see it."),
            ("The exact place is hidden", "Other users see an approximate point on the map; only you and our staff see the exact one."),
            ("Photos are cleaned", "Hidden location and camera data are removed. An AI service (Anthropic) then reads the photo and the details you wrote about the animal to suggest matches."),
            ("No advertising", "No analytics, no tracking, and only two cookies of our own. Google's button may use its own on the Sign in and Create account pages."),
        ]);
        cut.Find("h1 + p + p").TextContent.ShouldBe($"Questions? Write to {Contact}.");
        cut.Find("h1 + p + p a").GetAttribute("href").ShouldBe($"mailto:{Contact}");
        block.QuerySelectorAll("h1, h3").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-3")]
    public void Page_StandsOnTheBoard_HasNoInjectedService_AndTheSameMarkupForEveryone()
    {
        typeof(Privacy).GetCustomAttributes<Microsoft.AspNetCore.Components.LayoutAttribute>().ShouldHaveSingleItem().LayoutType.Name.ShouldBe("BleedLayout");
        // FEAT-040: the only injected thing is the setting that names the number of days (a value read from the settings file, not a call to any service).
        typeof(Privacy).GetProperties(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(p => p.GetCustomAttributes<Microsoft.AspNetCore.Components.InjectAttribute>().Any())
            .Select(p => p.PropertyType)
            .ShouldBe([typeof(Microsoft.Extensions.Options.IOptions<AIAnimalFind.Web.Auth.AccountRemovalOptions>)], "an anonymous render calls no service");
        var cut = Page();
        cut.Find("div.wrap-wide.my-page.pv-page > h1.page-title").TextContent.ShouldBe("Privacy");
        cut.Markup.ShouldNotContain("view-transition-name");
        cut.Markup.ShouldNotContain("style=");
    }
}
