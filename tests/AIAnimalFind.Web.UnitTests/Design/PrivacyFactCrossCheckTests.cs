using System.Reflection;
using System.Text.RegularExpressions;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Http;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>
/// FEAT-015 QA: the privacy page names facts that the Web project itself decides (where a map or the Google button is drawn, which cookies
/// exist, what the delete page promises). These tests tie the page text to that code, so a later change of the code that would make a
/// sentence untrue fails here (BR-1, US-3).
/// </summary>
public sealed partial class PrivacyFactCrossCheckTests : WebTestContext
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRun();

    private string PageText() =>
        WhitespaceRun().Replace(string.Join(" ", Render<Privacy>(p => p.AddCascadingValue(State(Anonymous()))).Nodes.Select(n => n.TextContent)), " ").Trim();

    [Theory]
    [InlineData("/listings", true)]
    [InlineData("/Listings", true)]
    [InlineData("/listings/new", true)]
    [InlineData("/listings/3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10/edit", true)]
    [InlineData("/listings/3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10", true)]
    [InlineData("/", false)]
    [InlineData("/login", false)]
    [InlineData("/register", false)]
    [InlineData("/privacy", false)]
    [InlineData("/account/delete", false)]
    [Trait("AC", "FEAT-015/BR-1")]
    public void OpenStreetMapSentence_MatchesThePagesThatDrawAMap(string path, bool map)
    {
        // The page says: the search page and the pages where you publish or edit a listing (FEAT-035: and the page of a listing, which shows a read-only map).
        ListingPaths.UsesMap(new PathString(path)).ShouldBe(map);
        PageText().ShouldContain("on the pages with a map (the search page, the page of a listing and the pages where you publish or edit a listing)");
    }

    [Theory]
    [InlineData("/login", true)]
    [InlineData("/register", true)]
    [InlineData("/Login", true)]
    [InlineData("/", false)]
    [InlineData("/privacy", false)]
    [InlineData("/listings", false)]
    [InlineData("/listings/new", false)]
    [InlineData("/account/delete", false)]
    [Trait("AC", "FEAT-015/BR-1")]
    public void GoogleSentence_MatchesTheOnlyTwoPagesWithTheGoogleProfile(string path, bool google)
    {
        CspProfiles.UsesGoogleProfile(new PathString(path)).ShouldBe(google);
        CspProfiles.GooglePaths.Count.ShouldBe(2);
        PageText().ShouldContain("on the Sign in and Create account pages only, your browser loads Google's sign-in button");
    }

    [Fact]
    [Trait("AC", "FEAT-015/BR-1")]
    public void PrivacyPage_ItselfDrawsNoMapAndNoGoogleButton()
    {
        var path = new PathString("/privacy");
        ListingPaths.UsesMap(path).ShouldBeFalse();
        ListingPaths.UsesLocationProfile(path).ShouldBeFalse();
        CspProfiles.UsesGoogleProfile(path).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-015/BR-1")]
    public void CookieSentence_TwoCookiesOfOurOwn_MatchesTheCookieNamesInTheCode()
    {
        // "two cookies of our own": exactly two names are defined, both host-prefixed (Secure, no Domain), and no other cookie is written.
        var names = typeof(SessionCookie).GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(f => f.IsLiteral && f.Name.EndsWith("CookieName", StringComparison.Ordinal))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Order()
            .ToList();
        names.ShouldBe(["__Host-aaf.af", "__Host-aaf.session"]);

        var writers = SourceTree.ShippedFiles()
            .Where(p => Path.GetExtension(p) is ".cs" or ".razor" or ".js")
            .Where(p => Regex.IsMatch(File.ReadAllText(p), @"Cookies\.Append|\.Cookies\.Delete|document\.cookie|new CookieOptions", RegexOptions.None, TimeSpan.FromSeconds(5)))
            .Select(p => Path.GetRelativePath(SourceTree.WebProject, p).Replace('\\', '/'))
            .Order()
            .ToList();
        writers.ShouldBeEmpty("a new place that writes a cookie means /privacy (Cookies) must be revised first");

        PageText().ShouldContain("We use two cookies of our own, both needed for the site to work, and no others");
    }

    [Fact]
    [Trait("AC", "FEAT-015/BR-1")]
    public void DeleteAccountPage_AndPrivacyPage_SayTheSameNumbers()
    {
        var page = PageText();

        // 7 days of backups and 24 hours of e-mail address are promised on both screens.
        UiText.AccountDeleteBackupNote.ShouldContain("up to 7 days");
        page.ShouldContain("Backups can keep copies for up to 7 days.");
        UiText.AccountDeleteKeptEmail.ShouldContain("24 hours");
        page.ShouldContain("(within 24 hours after your data is erased; if erasure is delayed it can take longer, up to 30 days)");

        // The same four things go and the same three stay.
        page.ShouldContain("It removes your account and sign-in details, all your listings (open, closed or deleted) and photos, the AI data of your listings (normally within 24 hours, see \"AI photo matching\"), the comments of your reports, your contact requests and your match confirmations.");
        UiText.AccountDeleteDeletedReportTexts.ShouldContain("comments of the reports you filed");
        UiText.AccountDeleteKeptReports.ShouldContain("shown as from a deleted user");
        page.ShouldContain("reports you filed on other people's listings (shown as from a deleted user)");
        UiText.AccountDeleteKeptAudit.ShouldContain("anonymous id");
        page.ShouldContain("moderation records with an anonymous id only");

        // Recheck R-3: the logs that stay and the contact requests that go are on both screens.
        UiText.AccountDeleteKeptLogs.ShouldContain("age out on their own schedule");
        page.ShouldContain("Server logs (account events with a shortened e-mail address and an IP address) are not erased when you delete your account; they age out on their own schedule.");
        UiText.AccountDeleteDeletedContactRequests.ShouldContain("contact requests");
        page.ShouldContain("the comments of your reports, your contact requests and your match confirmations.");
    }

    [Fact]
    [Trait("AC", "FEAT-015/Q-B")]
    public void DeleteListingWarning_AndPrivacyPage_AgreeOnWhatASingleDeleteDoes()
    {
        // The warning promises what the page promises (FEAT-028): final, listing and photos deleted, reports and moderation records stay without the author's data.
        UiText.DeleteWarning.ShouldContain("This cannot be undone");
        UiText.DeleteWarning.ShouldContain("Your listing and photos are deleted");
        UiText.DeleteWarning.ShouldContain("reports keep only ids and a reason code, and moderators' own records of their actions stay");
        PageText().ShouldContain("Deleting a single listing hides it at once and cannot be undone: its details, including the exact point and chip number, its photos and the matching data about it are deleted, normally within 24 hours (at most 30 days if one of our services is down; it finishes by itself as soon as the service runs again).");
        PageText().ShouldContain("the report records keep only ids, a reason code and the times, and the records moderators made of their own actions (who acted, when and why) are kept");
    }

    [Fact]
    [Trait("AC", "FEAT-015/Q-A")]
    public void NoScreenPromisesMoreThanThePageDoes_NoOnlyToYouAndNoForGood()
    {
        // The page says staff can see the exact point and the e-mail address. No string of the site may say "only to you" about them.
        var strings = typeof(UiText).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (f.Name, Value: (string)f.GetRawConstantValue()!))
            .ToList();

        strings.Where(s => Regex.IsMatch(s.Value, @"shown only to you|for good|never shared|only you can see", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(5)))
            .Select(s => s.Name)
            .ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-015/US-1/S1")]
    public void LocationSentence_GridAndErrorFigures_AreAsTheFuzzerSaysThem()
    {
        // 300 m cell, error at most about 215 m: half the diagonal of a 300 m square is 212.1 m (rounded up to 215 on the page).
        var halfDiagonal = 300d * Math.Sqrt(2) / 2d;
        halfDiagonal.ShouldBeInRange(210d, 215d);

        var text = PageText();
        text.ShouldContain("grid square of about 300 metres");
        text.ShouldContain("up to about 215 metres away from the real one");
        text.ShouldContain("rounded to about 100 metres");
    }

    // ---- FEAT-037: each fact of "In short" next to the sentences it rests on (02-architecture.md 2.4)

    [Fact]
    [Trait("AC", "FEAT-037/US-3")]
    public void Fact1_EmailIsNotPublic_RestsOnTheContactAndVisibleSections_AndNamesTheStaff()
    {
        var text = PageText();

        text.ShouldContain("Another user gets your address only if you both agree; our staff can see it.");
        text.ShouldContain("Your address is shared only if both of you agree (the sender when sending the request, you when you accept)");
        text.ShouldContain("They cannot see your e-mail address, the exact location or the chip number.");
        text.ShouldContain("Staff (Moderators and Admins) can also see the exact location, the chip number and your account e-mail address");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-3")]
    public void Fact2_TheExactPlaceIsHidden_RestsOnTheLocationSection_AndNamesTheStaff()
    {
        var text = PageText();

        text.ShouldContain("Other users see an approximate point on the map; only you and our staff see the exact one.");
        text.ShouldContain("Public pages show the centre of a grid square of about 300 metres instead");
        text.ShouldContain("Only you and staff see the exact point.");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-3")]
    public void Fact3_PhotosAreCleaned_RestsOnThePhotosAndAiSections_AndNamesTheAiService()
    {
        var text = PageText();

        text.ShouldContain("Hidden location and camera data are removed. An AI service (Anthropic) then reads the photo and the details you wrote about the animal to suggest matches.");
        text.ShouldContain("This removes location, camera and other hidden data from the file and we do not keep the original.");
        text.ShouldContain("each photo is sent, one after another, to Anthropic (the company behind the Claude model)");
    }

    [Fact]
    [Trait("AC", "FEAT-037/US-3")]
    public void Fact4_NoAdvertising_RestsOnTheCookiesSection_AndNamesGoogleOnTheTwoPages()
    {
        var text = PageText();

        text.ShouldContain("No analytics, no tracking, and only two cookies of our own. Google's button may use its own on the Sign in and Create account pages.");
        text.ShouldContain("We use two cookies of our own, both needed for the site to work, and no others");
        text.ShouldContain("We do not use analytics, advertising or tracking.");
        text.ShouldContain("The sign-in button of Google (see below) may use Google's own cookies on the Sign in and Create account pages");
    }
}
