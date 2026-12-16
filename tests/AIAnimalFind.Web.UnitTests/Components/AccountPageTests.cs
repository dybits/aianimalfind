using System.Security.Claims;
using System.Text.RegularExpressions;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using AccountPage = AIAnimalFind.Web.Components.Pages.Account;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The account page of FEAT-038: the tag card, the first sheet and what each part that fails alone does to them.</summary>
public sealed partial class AccountPageTests : WebTestContext
{
    private static readonly DateTimeOffset _now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IMainApiClient> _main = new(MockBehavior.Strict);
    private readonly DefaultHttpContext _http = new();

    public AccountPageTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<TimeProvider>(new Microsoft.Extensions.Time.Testing.FakeTimeProvider(_now));
        Listings(Active());
        Requests();
        _main.Setup(m => m.GetEmailPreferencesForAccountAsync(Any)).ReturnsAsync(MainResult<EmailPreferencesWire>.Success(new EmailPreferencesWire()));
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private static MyListingWire Listing(string status = "Active", int matches = 0, string title = "Lost dog - Kaunas", Guid? id = null, Guid? photo = null, int age = 0) => new()
    {
        Id = id ?? Guid.NewGuid(),
        Title = title,
        Status = status,
        NewMatchCount = matches,
        ThumbnailPhotoId = photo,
        OccurredOn = new DateOnly(2026, 12, 14),
        CreatedAt = _now.AddDays(-age),
    };

    private static MyListingWire[] Active(int count = 1) => [.. Enumerable.Range(0, count).Select(i => Listing(title: $"Listing {i}", age: i))];

    private static ContactRequestItemWire Request(string status = "Open", int days = 2) => new() { Id = Guid.NewGuid(), Status = status, ExpiresAt = _now.AddDays(days) };

    private static MainResult<T> Fails<T>(MainUnavailableReason reason = MainUnavailableReason.ConnectionFailed, int? status = null) =>
        MainResult<T>.Failed(new MainFailure(status, null, MainFailure.NoFieldErrors, null, "00-abc", reason));

    private void Listings(params MyListingWire[] items) =>
        _main.Setup(m => m.GetMyListingsForAccountAsync(Any)).ReturnsAsync(MainResult<MyListingsWire>.Success(new MyListingsWire { Items = [.. items], Page = 1, PageSize = 50, Total = items.Length }));

    private void ListingsPage(MyListingsWire page) =>
        _main.Setup(m => m.GetMyListingsForAccountAsync(Any)).ReturnsAsync(MainResult<MyListingsWire>.Success(page));

    private void Requests(params ContactRequestItemWire[] items) =>
        _main.Setup(m => m.GetReceivedRequestsForAccountAsync(Any)).ReturnsAsync(MainResult<ContactRequestPageWire>.Success(new ContactRequestPageWire { Items = [.. items], Page = 1, PageSize = 20, Total = items.Length }));

    private IRenderedComponent<AccountPage> Render(ClaimsPrincipal? user = null) =>
        Render<AccountPage>(p => p.AddCascadingValue(State(user ?? VerifiedUser("anna.k@example.com"))).AddCascadingValue(_http));

    private static string Text(IRenderedComponent<AccountPage> cut, string selector) => cut.Find(selector).TextContent.Trim();

    private static string[] Rows(IRenderedComponent<AccountPage> cut) => [.. cut.FindAll("[data-account-rows] > li[data-row]").Select(row => row.GetAttribute("data-row")!)];

    // ---- the first sheet ----

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void NewPerson_SeesFirstSteps_WithTwoStartLinks_AndWelcomeNotBack()
    {
        Listings();

        var cut = Render(User());

        Text(cut, "h1").ShouldBe("Welcome");
        Text(cut, "#ac-first-heading").ShouldBe("First steps");
        Rows(cut).ShouldBe(["verify", "lost", "found"]);
        cut.Find("li[data-row=lost] a").GetAttribute("href").ShouldBe("/listings/new?type=lost");
        cut.Find("li[data-row=found] a").GetAttribute("href").ShouldBe("/listings/new?type=found");
        Text(cut, "[data-account-on-board]").ShouldBe("0");
        cut.FindAll("[data-account-calm]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void NewPerson_Verified_SeesOnlyTheTwoStartRows()
    {
        Listings();

        Rows(Render()).ShouldBe(["lost", "found"]);
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void QuietPerson_SeesTheCalmLineAndTheListWithTheOpenButtons_AndWelcomeBack()
    {
        Listings(Active(4));

        var cut = Render();

        Text(cut, "h1").ShouldBe("Welcome back");
        Text(cut, "#ac-first-heading").ShouldBe("Your listings");
        Text(cut, "[data-account-calm]").ShouldBe("Nothing is waiting for you right now. Look-alikes found by our AI are on the page of each listing.");
        Rows(cut).ShouldBeEmpty();
        cut.FindAll("ul[data-account-listings] > li").Count.ShouldBe(3);
        cut.FindAll("ul[data-account-listings] a.ac-act").Select(a => a.TextContent).ShouldAllBe(text => text == "Open");
        cut.Find("[data-account-all]").GetAttribute("href").ShouldBe("/my/listings");
        Text(cut, "[data-account-on-board]").ShouldBe("4");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void Listing_ShowsThePhotoThroughTheProxy_OrThePaw_AndAnOpenLabelWithTheTitle()
    {
        var withPhoto = Guid.NewGuid();
        var photo = Guid.NewGuid();
        Listings(Listing(id: withPhoto, photo: photo, title: "A"), Listing(title: "B", age: 1));

        var items = Render().FindAll("ul[data-account-listings] > li");

        var img = items[0].QuerySelector("img")!;
        img.GetAttribute("src").ShouldBe($"/listing-photos/{withPhoto:D}/{photo:D}/thumb");
        img.GetAttribute("loading").ShouldBe("lazy");
        img.GetAttribute("alt").ShouldBe(string.Empty);
        items[0].QuerySelector("a.ac-act")!.GetAttribute("aria-label").ShouldBe("Open A");
        items[1].QuerySelector("img").ShouldBeNull();
        items[1].QuerySelector(".ac-nophoto")!.GetAttribute("aria-hidden").ShouldBe("true");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void OneMatchOnOneListing_ShowsTheRowWithALinkToItsMatches()
    {
        var id = Guid.NewGuid();
        Listings(Listing(id: id, matches: 1, title: "Lost dog - Kaunas"), Listing(age: 2));

        var cut = Render();

        Text(cut, "#ac-first-heading").ShouldBe("Waiting for you");
        Rows(cut).ShouldBe(["matches"]);
        var row = cut.Find("li[data-row=matches]");
        row.QuerySelector("strong")!.TextContent.ShouldBe("1 possible match");
        row.QuerySelector("p")!.TextContent.ShouldBe("Lost dog - Kaunas");
        row.QuerySelector("a")!.GetAttribute("href").ShouldBe($"/listings/{id:D}#possible-matches");
        row.QuerySelector("a")!.TextContent.ShouldBe("See the match");
        Text(cut, "#ac-listings-heading").ShouldBe("Your listings");
        cut.FindAll("[data-account-calm]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void SeveralMatches_OnSeveralListings_LinkToMyListings_AndNameTheOthers()
    {
        Listings(Listing(matches: 2, title: "First"), Listing(matches: 1, title: "Second", age: 1), Listing(matches: 1, title: "Third", age: 2));

        var row = Render().Find("li[data-row=matches]");

        row.QuerySelector("strong")!.TextContent.ShouldBe("4 possible matches");
        row.QuerySelector("p")!.TextContent.ShouldBe("First and 2 other listings");
        row.QuerySelector("a")!.GetAttribute("href").ShouldBe("/my/listings");
        row.QuerySelector("a")!.TextContent.ShouldBe("See my listings");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void ManyListings_MoreThanTheFirstPage_ShowNoMatchNumber_AndFiftyPlus()
    {
        ListingsPage(new MyListingsWire { Items = [.. Enumerable.Range(0, 50).Select(i => Listing(matches: i == 0 ? 1 : 0, age: i))], Page = 1, PageSize = 50, Total = 75 });

        var cut = Render();

        Text(cut, "[data-account-on-board]").ShouldBe("50+");
        var row = cut.Find("li[data-row=matches]");
        row.QuerySelector("strong")!.TextContent.ShouldBe("New possible matches");
        row.QuerySelector("a")!.GetAttribute("href").ShouldBe("/my/listings");
        cut.FindAll("dd").Select(d => d.TextContent).ShouldAllBe(text => !text.Contains("75", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("AC", "FEAT-038/US-1")]
    [InlineData(1, "1 contact request")]
    [InlineData(3, "3 contact requests")]
    public void OpenRequests_ShowTheRowWithTheEarliestDeadlineAndAnAnswerLink(int count, string title)
    {
        Requests([.. Enumerable.Range(0, count).Select(i => Request(days: 5 - i))]);

        var cut = Render();

        Rows(cut).ShouldBe(["requests"]);
        var row = cut.Find("li[data-row=requests]");
        row.QuerySelector("strong")!.TextContent.ShouldBe(title);
        row.QuerySelector("p")!.TextContent.ShouldBe(ContactTexts.Deadline(_now.AddDays(5 - (count - 1))));
        row.QuerySelector("a")!.GetAttribute("href").ShouldBe("/my/contact-requests");
        row.QuerySelector("a")!.TextContent.ShouldBe("Answer");
        Text(cut, "[data-account-to-answer]").ShouldBe(count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void ManyRequests_WithMoreBehind_ShowTwentyPlus_AndNoDeadline()
    {
        _main.Setup(m => m.GetReceivedRequestsForAccountAsync(Any)).ReturnsAsync(MainResult<ContactRequestPageWire>.Success(
            new ContactRequestPageWire { Items = [.. Enumerable.Range(0, 20).Select(_ => Request())], Page = 1, PageSize = 20, Total = 31 }));

        var cut = Render();

        Text(cut, "[data-account-to-answer]").ShouldBe("20+");
        var row = cut.Find("li[data-row=requests]");
        row.QuerySelector("strong")!.TextContent.ShouldBe("20+ contact requests");
        row.QuerySelector("p")!.TextContent.ShouldBe("Open the list to see the dates.");
        cut.Markup.ShouldNotContain("Answer by");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void OnlyClosedListings_SayThereIsNoActiveListing_AndOfferBothLinks()
    {
        Listings(Listing("Closed"), Listing("Removed"));

        var cut = Render();

        Text(cut, "[data-account-no-active]").ShouldBe("You have no active listings.");
        cut.FindAll("[data-account-calm]").ShouldBeEmpty();
        cut.FindAll(".btn-row a").Select(a => a.GetAttribute("href")).ShouldBe(["/listings/new?type=lost", "/listings/new?type=found"]);
        cut.FindAll("ul[data-account-listings]").ShouldBeEmpty();
        Text(cut, "h1").ShouldBe("Welcome back");
        Text(cut, "[data-account-on-board]").ShouldBe("0");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void UnverifiedPerson_WithListings_SeesTheVerifyRowFirst_AndTheStatusLinksToVerification()
    {
        Listings(Active(2));
        Requests(Request());

        var cut = Render(User());

        Rows(cut).ShouldBe(["verify", "requests"]);
        cut.Find("li[data-row=verify] a").GetAttribute("href").ShouldBe("/account/email-verification");
        var pill = cut.Find("a[data-account-status]");
        pill.GetAttribute("href").ShouldBe("/account/email-verification");
        pill.TextContent.Trim().ShouldBe("E-mail not verified");
        pill.QuerySelector("svg")!.GetAttribute("aria-hidden").ShouldBe("true");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void VerifiedPerson_SeesTheVerifiedPill_AsALinkToo_AndNoVerifyRow()
    {
        var cut = Render();

        var pill = cut.Find("a[data-account-status]");
        pill.TextContent.Trim().ShouldBe("E-mail verified");
        pill.GetAttribute("href").ShouldBe("/account/email-verification");
        Rows(cut).ShouldNotContain("verify");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void Moderator_AndAdmin_SeeTheSamePage()
    {
        var plain = Anonymise(Render(VerifiedUser()).Markup);
        foreach (var role in new[] { "Moderator", "Admin" })
        {
            using var other = new AccountPageTests();
            Anonymise(other.Render(VerifiedUser("anna.k@example.com", role)).Markup).ShouldBe(plain);
        }
    }

    private static string Anonymise(string markup) => GuidPattern().Replace(markup, "<id>");

    [GeneratedRegex("[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}")]
    private static partial Regex GuidPattern();

    // ---- parts that fail ----

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void ListingsFailing_Alone_ShowsOneNoticeAndDashes_ButKeepsTheRequestRow()
    {
        _main.Setup(m => m.GetMyListingsForAccountAsync(Any)).ReturnsAsync(Fails<MyListingsWire>());
        Requests(Request());

        var cut = Render();

        Text(cut, "[data-listings-unavailable]").ShouldBe(UiText.ListingsUnavailable);
        cut.FindAll("[data-requests-unavailable]").ShouldBeEmpty();
        Text(cut, "h1").ShouldBe("Welcome");
        cut.Find("[data-account-on-board]").TextContent.ShouldBe("–not available");
        Text(cut, "[data-account-to-answer]").ShouldBe("1");
        Rows(cut).ShouldBe(["requests"]);
        cut.FindAll("[data-account-calm], [data-account-no-active], ul[data-account-listings]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void ListingsWaking_ShowsTheWakingNotice_NotTheOtherText()
    {
        _main.Setup(m => m.GetMyListingsForAccountAsync(Any)).ReturnsAsync(Fails<MyListingsWire>(MainUnavailableReason.Waking));

        var cut = Render();

        cut.FindAll("[data-wake-status]").Count.ShouldBe(1);
        cut.FindAll("[data-listings-unavailable]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void RequestsFailing_Alone_SayTheContactIsUnavailable_AndKeepTheListingsWithoutTheCalmLine()
    {
        Requests();
        _main.Setup(m => m.GetReceivedRequestsForAccountAsync(Any)).ReturnsAsync(Fails<ContactRequestPageWire>());

        var cut = Render();

        Text(cut, "[data-requests-unavailable]").ShouldBe(ContactTexts.ContactUnavailable);
        cut.FindAll("[data-listings-unavailable]").ShouldBeEmpty();
        cut.Find("[data-account-to-answer]").TextContent.ShouldBe("–not available");
        Text(cut, "[data-account-on-board]").ShouldBe("1");
        cut.FindAll("[data-account-calm]").ShouldBeEmpty();
        cut.FindAll("ul[data-account-listings] > li").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void AllFailing_ShowsOneNotice_AndTheSettingsSentence_AndStillTheDeleteLink()
    {
        _main.Setup(m => m.GetMyListingsForAccountAsync(Any)).ReturnsAsync(Fails<MyListingsWire>(status: 401));
        _main.Setup(m => m.GetReceivedRequestsForAccountAsync(Any)).ReturnsAsync(Fails<ContactRequestPageWire>());
        _main.Setup(m => m.GetEmailPreferencesForAccountAsync(Any)).ReturnsAsync(Fails<EmailPreferencesWire>());

        var cut = Render();

        cut.FindAll(".notice").Count(n => n.HasAttribute("data-listings-unavailable") || n.HasAttribute("data-requests-unavailable")).ShouldBe(1);
        cut.FindAll("[data-settings-unavailable]").Count.ShouldBe(1);
        cut.Find("a[data-delete-account]").ShouldNotBeNull();
        Text(cut, "h1").ShouldBe("Welcome");
        _http.Response.StatusCode.ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void FullPageOfActive_WithMoreBehind_DoesNotSayNothingIsWaiting()
    {
        ListingsPage(new MyListingsWire { Items = [.. Enumerable.Range(0, 50).Select(i => Listing(age: i))], Page = 1, PageSize = 50, Total = 51 });

        var cut = Render();

        cut.FindAll("[data-account-calm]").ShouldBeEmpty();
        Text(cut, "[data-account-on-board]").ShouldBe("50+");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-2")]
    public void TheDeleteLink_HasATrashIcon_OneLink_SameTextAndHook()
    {
        var links = Render().FindAll("a[data-delete-account]");

        links.Count.ShouldBe(1);
        links[0].TextContent.Trim().ShouldBe("Delete my account");
        links[0].QuerySelectorAll("svg[aria-hidden=true]").Length.ShouldBe(1);
        links[0].QuerySelector("use")!.GetAttribute("href").ShouldEndWith("#i-trash");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void TheStyleSheet_PawIsMarigoldWithInk_GapHeadingBeatsNoteH2_AndSaveHasAGap()
    {
        var css = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var account = css[css.IndexOf("/* FEAT-038: the account page", StringComparison.Ordinal)..];

        account.ShouldContain(".ac-paw {\n  display: grid;\n  place-items: center;\n  width: 84px;\n  height: 84px;\n  margin-top: var(--s2);\n  border-radius: 50%;\n  background: var(--marigold);\n  color: var(--ink);");
        account.ShouldContain(".note h2.ac-gap {\n  margin: var(--s6) 0 var(--s3);");
        account.ShouldContain(".ac-sheet .hint + .button {\n  margin-top: var(--s4);");
        account.ShouldContain(".ac-delete-link a {");
        account.ShouldContain("color: var(--danger-text);");
    }

    // ---- the cold start ----

    // ---- calls ----

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void TheThreeCalls_StartBeforeAnyFinishes()
    {
        var listings = new TaskCompletionSource<MainResult<MyListingsWire>>();
        var requests = new TaskCompletionSource<MainResult<ContactRequestPageWire>>();
        var prefs = new TaskCompletionSource<MainResult<EmailPreferencesWire>>();
        var started = 0;
        _main.Setup(m => m.GetMyListingsForAccountAsync(Any)).Returns(() => { started++; return listings.Task; });
        _main.Setup(m => m.GetReceivedRequestsForAccountAsync(Any)).Returns(() => { started++; return requests.Task; });
        _main.Setup(m => m.GetEmailPreferencesForAccountAsync(Any)).Returns(() => { started++; return prefs.Task; });

        var cut = Render();

        started.ShouldBe(3, "no call waits for another");
        listings.SetResult(MainResult<MyListingsWire>.Success(new MyListingsWire { Items = [] }));
        requests.SetResult(MainResult<ContactRequestPageWire>.Success(new ContactRequestPageWire { Items = [] }));
        prefs.SetResult(MainResult<EmailPreferencesWire>.Success(new EmailPreferencesWire()));
        cut.WaitForAssertion(() => cut.Find("#ac-first-heading").TextContent.ShouldBe("First steps"));
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void ThePage_NeverAsksForMatchesOrTheSummary_SoNothingIsMarkedAsSeen()
    {
        Listings(Listing(matches: 2));

        Render();

        _main.Verify(m => m.GetChipMatchesAsync(It.IsAny<Guid>(), Any), Times.Never);
        _main.Verify(m => m.GetMatchesAsync(It.IsAny<Guid>(), It.IsAny<int>(), Any), Times.Never);
        _main.Verify(m => m.GetContactSummaryAsync(Any), Times.Never);
        _main.Verify(m => m.GetMyListingsAsync(It.IsAny<int>(), It.IsAny<int>(), Any), Times.Never);
    }

    // ---- markup ----

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void HostileTitleAndEmail_AreEncoded_InTextAndInTheAriaLabel()
    {
        var title = "<img src=x onerror=alert(1)>\"'";
        var email = new string('a', 50) + "<b>x</b>@e.com";
        Listings(Listing(matches: 1, title: title));

        var cut = Render(VerifiedUser(email));

        cut.FindAll("img").ShouldBeEmpty();
        cut.FindAll("b").ShouldBeEmpty();
        Text(cut, "[data-account-email]").ShouldBe(email);
        cut.Find("li[data-row=matches] p").TextContent.ShouldBe(title);
        cut.Find("li[data-row=matches] a").GetAttribute("aria-label").ShouldBe($"See the match: {title}");
        cut.Find("ul[data-account-listings] a.ac-act").GetAttribute("aria-label").ShouldBe($"Open {title}");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void Markup_HasOneH1_OneH2PerSheet_DecorationHidden_NoInlineStyleNoViewTransition()
    {
        Listings(Listing(matches: 1));

        var cut = Render();

        cut.FindAll("h1").Count.ShouldBe(1);
        cut.FindAll("section.ac-sheet").ShouldAllBe(sheet => sheet.QuerySelectorAll("h2").Length >= 1);
        cut.Find("section[data-match-emails]").QuerySelectorAll("h2").Length.ShouldBe(1);
        cut.Find(".ac-hole").GetAttribute("aria-hidden").ShouldBe("true");
        cut.Find(".ac-paw").GetAttribute("aria-hidden").ShouldBe("true");
        cut.Markup.ShouldNotContain("style=");
        cut.Markup.ShouldNotContain("view-transition");
        cut.Markup.ShouldNotContain("<script");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void TheNumbers_AreLinksOfAtLeastTheTwoTargets_AndTheCardIsBeforeTheSheets()
    {
        var cut = Render();

        cut.Find("dl.ac-numbers dt:nth-of-type(1) a, dl.ac-numbers > div:nth-child(1) dt a").GetAttribute("href").ShouldBe("/my/listings");
        cut.Find("dl.ac-numbers > div:nth-child(2) dt a").GetAttribute("href").ShouldBe("/my/contact-requests");
        cut.Find("a.button.accent[href='/listings/new']").TextContent.Trim().ShouldBe("New listing");
        cut.Find(".ac-desk").Children.Select(c => c.ClassList.Contains("ac-tag") ? "tag" : c.ClassList.Contains("ac-right") ? "right" : "?").ShouldBe(["tag", "right"]);
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-2")]
    public void TheSettingsSheet_KeepsItsHooks()
    {
        var cut = Render();

        var sheet = cut.Find("section[data-match-emails]");
        sheet.ClassList.ShouldContain("note");
        sheet.QuerySelector("form[action='/account/match-emails'] input#ai-match-emails[name=aiMatchEmails][data-ai-match-emails]").ShouldNotBeNull();
        sheet.QuerySelector("button[data-save-match-emails]").ShouldNotBeNull();
        sheet.QuerySelector("[data-ai-match-help]").ShouldNotBeNull();
    }

    // ---- the style sheet ----

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void TheStyleSheet_DrawsTheSwitchOnlyWhenColoursAreKept_AndHasNoUrlOrViewTransition()
    {
        var css = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var account = css[css.IndexOf("/* FEAT-038: the account page", StringComparison.Ordinal)..];

        var drawn = account.IndexOf("appearance: none", StringComparison.Ordinal);
        var media = account.IndexOf("@media screen and (forced-colors: none)", StringComparison.Ordinal);
        media.ShouldBeGreaterThan(-1);
        drawn.ShouldBeGreaterThan(media);
        account.IndexOf("appearance", StringComparison.Ordinal).ShouldBe(drawn, "the drawn switch has one place, inside the forced-colors query");
        account.ShouldNotContain("url(");
        account.ShouldNotContain("view-transition");
        account.ShouldNotContain("stretch");
        account.ShouldContain("(min-width: 60em) and (min-height: 44rem)");
        NewTokenLiteral().IsMatch(account.Replace("rgba(", string.Empty, StringComparison.Ordinal)).ShouldBeFalse("colours come from the tokens, not from hex literals");
    }

    [GeneratedRegex("#[0-9a-fA-F]{3,8}\\b")]
    private static partial Regex NewTokenLiteral();
}
