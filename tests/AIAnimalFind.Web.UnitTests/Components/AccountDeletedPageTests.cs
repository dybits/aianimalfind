using System.Reflection;
using AIAnimalFind.Web.Auth.Account;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using DeletedPage = AIAnimalFind.Web.Components.Pages.AccountDeleted;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The public "your account was deleted" page: static text, a strictly parsed UTC minute, no personal data, nothing promised.</summary>
public sealed class AccountDeletedPageTests : WebTestContext
{
    private static readonly DateTimeOffset _now = new(2026, 10, 27, 10, 20, 30, TimeSpan.Zero);

    public AccountDeletedPageTests()
    {
        Services.AddSingleton<TimeProvider>(new FakeTimeProvider(_now));
    }

    private IRenderedComponent<DeletedPage> RenderPage(string? at)
    {
        var uri = at is null ? "/account/deleted" : "/account/deleted?at=" + Uri.EscapeDataString(at);
        Services.GetRequiredService<NavigationManager>().NavigateTo(uri);
        return Render<DeletedPage>();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-4/S1")]
    public void ValidAt_ShowsTheUtcTime_TheHeadingAndTheBackupNote()
    {
        var cut = RenderPage("2026-10-27T10:15Z");

        cut.Find("h1").TextContent.ShouldBe("Your account and data were deleted");
        cut.Find("[data-deleted-at]").TextContent.ShouldBe("Deleted on 27 October 2026, 10:15 UTC.");
        cut.Find("[data-backup-note]").TextContent.ShouldBe("Backups may keep copies for up to 7 days.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("2026-10-27T10:15:00Z")]
    [InlineData("2026-10-27 10:15Z")]
    [InlineData("2026-10-27T10:15")]
    [InlineData("2026-10-27T10:15+02:00")]
    [InlineData("2026-10-27T25:15Z")]
    [InlineData("2026-13-27T10:15Z")]
    [InlineData("2026-10-27T10:15Zextra")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("2027-10-27T10:15Z")]
    [InlineData("2026-10-27T10:21Z")]
    [Trait("AC", "FEAT-010/US-4/S3")]
    public void MalformedMissingOrFutureAt_IsLeftOut_AndTheRestOfThePageIsTheSame(string? at)
    {
        var cut = RenderPage(at);

        cut.FindAll("[data-deleted-at]").ShouldBeEmpty();
        cut.Find("h1").TextContent.ShouldBe("Your account and data were deleted");
        cut.Find("[data-backup-note]").ShouldNotBeNull();
        if (at is { Length: > 0 })
        {
            cut.Markup.ShouldNotContain(at.Replace("<", "&lt;", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("2026-10-27T10:20Z")]
    [InlineData("2026-10-27T10:19Z")]
    [InlineData("2020-01-01T00:00Z")]
    [Trait("AC", "FEAT-010/US-4/S1")]
    public void PastOrCurrentMinute_IsAccepted(string at)
    {
        RenderPage(at).Find("[data-deleted-at]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-4/S2")]
    public void Page_ShowsNoPersonalData_AndTheOnlyMentionOfEmailIsTheGenericConfirmationSentence()
    {
        var cut = RenderPage("2026-10-27T10:15Z");

        cut.Markup.ShouldNotContain("@");
        cut.Markup.ShouldNotContain("confirmation message", Case.Insensitive);
        cut.Find("[data-mail-note]").TextContent.ShouldContain("email", Case.Insensitive);
        cut.FindAll("h1, p:not([data-mail-note]), a").Select(element => element.TextContent).ShouldAllBe(text => !text.Contains("email", StringComparison.OrdinalIgnoreCase));
        cut.FindAll("form").ShouldBeEmpty();
        cut.FindAll("input").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-4/S3")]
    public void Reload_GivesIdenticalMarkup()
    {
        var first = RenderPage("2026-10-27T10:15Z").Markup;
        var second = RenderPage("2026-10-27T10:15Z").Markup;

        second.ShouldBe(first);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-4/S1")]
    public void Page_OffersTheHomePageAndANewAccount()
    {
        var cut = RenderPage(null);

        cut.Find("a[data-home]").GetAttribute("href").ShouldBe("/");
        cut.Find("a[data-register]").GetAttribute("href").ShouldBe("/register");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-4/S1")]
    public void Page_IsPublic_ForAnonymousVisitors()
    {
        typeof(DeletedPage).GetCustomAttributes<Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute>().ShouldHaveSingleItem();
        typeof(DeletedPage).GetCustomAttributes<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().ShouldBeEmpty();
        typeof(DeletedPage).GetCustomAttributes<RouteAttribute>().Select(r => r.Template).ShouldBe(["/account/deleted"]);
    }

    [Theory]
    [InlineData("2026-10-27T10:15Z", true)]
    [InlineData("2026-10-27T10:20Z", true)]
    [InlineData("2026-10-27T10:21Z", false)]
    [InlineData("2026-10-27T10:15:00Z", false)]
    [InlineData("2026-10-27T10:15+00:00", false)]
    [InlineData("2026-10-27", false)]
    [InlineData(null, false)]
    [Trait("AC", "FEAT-010/US-4/S3")]
    public void TryParseAt_IsStrictAndRejectsTheFuture(string? value, bool expected)
    {
        DeletionConfirmation.TryParseAt(value, _now, out var at).ShouldBe(expected);
        if (expected)
        {
            at.Offset.ShouldBe(TimeSpan.Zero);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public void Link_FormatsTheUtcMinuteAndEscapesTheColon()
    {
        DeletionConfirmation.Link(new DateTimeOffset(2026, 10, 27, 12, 15, 59, TimeSpan.FromHours(2))).ShouldBe("/account/deleted?at=2026-10-27T10%3A15Z");
    }

    [Theory]
    [InlineData("2026-10-27T10:15Z")]
    [InlineData("garbage")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("2027-10-27T10:15Z")]
    [Trait("AC", "FEAT-012/US-1/S12")]
    public void MailNote_IsTheSameGenericSentenceWithTheSpamHint_ForEveryAtValue(string? at)
    {
        var cut = RenderPage(at);

        cut.Find("[data-mail-note]").TextContent.ShouldBe(
            "If your account had a confirmed email address, you will also get one short confirmation email. It can take a while and may land in your spam folder. Your account and data are deleted either way.");
        cut.Find("[data-mail-note]").TextContent.ShouldContain("spam folder");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S12")]
    public void MailNote_NeverSaysWhetherThisPersonGetsAMail_AndIsStableOnReload()
    {
        var first = RenderPage("2026-10-27T10:15Z");
        var note = first.Find("[data-mail-note]").TextContent;

        note.ShouldNotContain("will be sent", Case.Insensitive);
        note.ShouldNotContain("was sent", Case.Insensitive);
        note.ShouldNotContain("@");
        RenderPage("2026-10-27T10:15Z").Find("[data-mail-note]").TextContent.ShouldBe(note);
        RenderPage(null).Find("[data-mail-note]").TextContent.ShouldBe(note);
    }
}
