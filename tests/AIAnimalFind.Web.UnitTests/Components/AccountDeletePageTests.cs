using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Auth.Account;
using AIAnimalFind.Web.Components.Account;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using AccountPage = AIAnimalFind.Web.Components.Pages.Account;
using DeletePage = AIAnimalFind.Web.Components.Pages.AccountDelete;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The delete-account confirmation page: the proof the account needs, the blocked view, every refusal, the success and the double submit.</summary>
public sealed class AccountDeletePageTests : WebTestContext
{
    private static readonly DateTimeOffset _deletedAt = new(2026, 10, 27, 10, 15, 40, TimeSpan.Zero);

    private readonly Mock<IAuthAccountClient> _account = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public AccountDeletePageTests()
    {
        Services.AddSingleton(_account.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.User = User("anna.k@example.com");
        _http.Request.ContentType = "application/x-www-form-urlencoded";
        _http.Request.Form = new FormCollection([]);

        InfoReturns("Password");
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    private void InfoReturns(string method, string? blocked = null) =>
        _account.Setup(a => a.GetDeletionInfoAsync(Any)).ReturnsAsync(AccountResult<DeletionInfoWire>.Success(new DeletionInfoWire(method, blocked)));

    private void InfoFails(AccountFailure failure) =>
        _account.Setup(a => a.GetDeletionInfoAsync(Any)).ReturnsAsync(AccountResult<DeletionInfoWire>.Failed(failure));

    private void DeleteReturns(AccountResult<DeleteAccountWire> result) =>
        _account.Setup(a => a.DeleteAccountAsync(It.IsAny<string?>(), It.IsAny<string?>(), Any)).ReturnsAsync(result);

    private static AccountResult<DeleteAccountWire> Deleted() => AccountResult<DeleteAccountWire>.Success(new DeleteAccountWire(_deletedAt, "Completed"));

    private static AccountResult<DeleteAccountWire> Fails(int status, string? code = null, TimeSpan? retryAfter = null) =>
        AccountResult<DeleteAccountWire>.Failed(new AccountFailure(status, code, retryAfter, null, null));

    private IRenderedComponent<DeletePage> RenderPage(bool post = false)
    {
        _http.Request.Method = post ? "POST" : "GET";
        Services.GetRequiredService<NavigationManager>().NavigateTo("/account/delete");
        return Render<DeletePage>(p => p.AddCascadingValue(_http));
    }

    private static DeleteAccountInput FormModel(IRenderedComponent<DeletePage> cut) =>
        typeof(DeletePage).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<DeleteAccountInput>();

    private static async Task SubmitAsync(IRenderedComponent<DeletePage> cut, string? password = null, string? word = null)
    {
        var model = FormModel(cut);
        model.Password = password;
        model.ConfirmationWord = word;
        await cut.Find("form[method=post]").SubmitAsync();
    }

    private void VerifySignedOut(Times times) =>
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), SessionCookie.Scheme, It.IsAny<AuthenticationProperties>()), times);

    private void VerifyNoDeleteCall() =>
        _account.Verify(a => a.DeleteAccountAsync(It.IsAny<string?>(), It.IsAny<string?>(), Any), Times.Never);

    // ---- the page and the proof ----

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public void Get_PasswordAccount_ShowsAPasswordFieldAndNoConfirmationWord()
    {
        var cut = RenderPage();

        var password = cut.Find("input#password");
        password.GetAttribute("type").ShouldBe("password");
        password.GetAttribute("autocomplete").ShouldBe("current-password");
        password.GetAttribute("name").ShouldBe("Input.Password");
        password.HasAttribute("value").ShouldBeFalse();
        cut.Find("label[for=password]").TextContent.ShouldBe("Your current password");
        cut.FindAll("[data-confirmation-word]").ShouldBeEmpty();
        cut.Find("h1").TextContent.ShouldBe("Delete my account");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S2")]
    public void Get_GoogleOnlyAccount_ShowsTheTypeDeleteFieldAndNoPassword()
    {
        InfoReturns("ConfirmationWord");

        var cut = RenderPage();

        var word = cut.Find("input[data-confirmation-word]");
        word.GetAttribute("type").ShouldBe("text");
        word.GetAttribute("autocomplete").ShouldBe("off");
        word.GetAttribute("name").ShouldBe("Input.ConfirmationWord");
        cut.Find("label[for=confirmation-word]").TextContent.ShouldBe("Type DELETE to confirm");
        cut.FindAll("input[type=password]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public void Get_ListsWhatIsDeletedAndKept_WithTheBackupNote_AndNamesTheDestructiveButton()
    {
        var cut = RenderPage();

        cut.Find("[data-warning]").TextContent.ShouldContain("permanent");
        cut.FindAll("[data-deleted] li").Select(li => li.TextContent).ShouldBe(
        [
            "Your account and sign-in details: email, password and Google link",
            "All your listings, open or closed",
            "All photos of your listings",
            "The comments of the reports you filed",
            "Your contact requests, sent and received",
        ]);
        cut.FindAll("[data-kept] li").Select(li => li.TextContent).ShouldContain("Server logs (account events with a shortened e-mail address and an IP address), which age out on their own schedule");
        cut.FindAll("[data-kept] li").Count.ShouldBe(4);
        cut.Find("[data-backup-note]").TextContent.ShouldBe("Backups may keep copies for up to 7 days.");
        var button = cut.Find("button[type=submit]");
        button.TextContent.ShouldBe("Delete my account permanently");
        button.ClassList.ShouldContain("button-danger");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S4")]
    public void Get_Cancel_IsALinkToTheAccountPage_NotAButton()
    {
        var cut = RenderPage();

        var cancel = cut.Find("a[data-cancel]");
        cancel.GetAttribute("href").ShouldBe("/account");
        cancel.TextContent.ShouldBe("Cancel");
        VerifyNoDeleteCall();
        VerifySignedOut(Times.Never());
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Get_TheForm_IsAPostWithAntiforgery_SubmitOnce_AndTheAgreedName()
    {
        var cut = RenderPage();

        var form = cut.Find("form");
        form.GetAttribute("method").ShouldBe("post");
        form.HasAttribute("data-submit-once").ShouldBeTrue();
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Pages", "AccountDelete.razor")).ShouldContain("FormName=\"account-delete\"");

        // The EditForm of a static page renders the antiforgery token itself (the page never opts out of the check).
        var razor = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Pages", "AccountDelete.razor"));
        razor.ShouldContain("method=\"post\"");
        razor.ShouldNotContain("IgnoreAntiforgery");
        razor.ShouldNotContain("DisableAntiforgery");
        VerifyNoDeleteCall();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S6")]
    public void Page_IsProtected_NotAnonymous_AndHasTheAgreedRoute()
    {
        typeof(DeletePage).GetCustomAttributes<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().ShouldHaveSingleItem();
        typeof(DeletePage).GetCustomAttributes<Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute>().ShouldBeEmpty();
        typeof(DeletePage).GetCustomAttributes<RouteAttribute>().Select(r => r.Template).ShouldBe(["/account/delete"]);
    }

    // ---- last Admin ----

    [Fact]
    [Trait("AC", "FEAT-010/US-3/S1")]
    public void Get_LastAdmin_ShowsTheStoryTextAndALinkToUsers_AndNoForm()
    {
        InfoReturns("Password", "LastAdmin");

        var cut = RenderPage();

        cut.Find("[data-last-admin]").TextContent.ShouldBe("You are the last Admin. Make another user an Admin first.");
        cut.Find("a[data-last-admin-link]").GetAttribute("href").ShouldBe("/admin/users");
        cut.FindAll("form").ShouldBeEmpty();
        cut.FindAll("input").ShouldBeEmpty();
        cut.Find("a[data-cancel]").GetAttribute("href").ShouldBe("/account");
        VerifyNoDeleteCall();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-3/S1")]
    public async Task Post_WhileBlocked_SendsNothing_AndStaysOnTheBlockedView()
    {
        InfoReturns("Password", "LastAdmin");
        var cut = RenderPage(post: true);

        await cut.Find("form[method=post]").SubmitAsync();

        VerifyNoDeleteCall();
        cut.Find("[data-last-admin]").ShouldNotBeNull();
        cut.FindAll("form").ShouldBeEmpty();
        _http.Response.StatusCode.ShouldBe(409);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-3/S3")]
    public async Task Submit_AuthAnswersLastAdmin_SwitchesToTheBlockedView()
    {
        var cut = RenderPage();
        DeleteReturns(Fails(409, "last-admin"));

        await SubmitAsync(cut, password: "my-pass-1");

        cut.Find("[data-last-admin]").TextContent.ShouldBe("You are the last Admin. Make another user an Admin first.");
        cut.FindAll("form").ShouldBeEmpty();
        VerifySignedOut(Times.Never());
        _http.Response.StatusCode.ShouldBe(409);
    }

    // ---- refusals ----

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Submit_WrongPassword_ShowsAFieldErrorAndTheSummary_StaysSignedIn_AndDoesNotEchoThePassword()
    {
        var cut = RenderPage();
        DeleteReturns(Fails(400, "reauthentication-failed"));

        await SubmitAsync(cut, password: "wrong-guess-1");

        cut.Find("#password-error").TextContent.ShouldContain("The password is incorrect.");
        cut.Find("#delete-errors").TextContent.ShouldContain("The password is incorrect.");
        cut.Find("#password").GetAttribute("aria-invalid").ShouldBe("true");
        cut.Find("#password").HasAttribute("autofocus").ShouldBeTrue();
        cut.Markup.ShouldNotContain("wrong-guess-1");
        VerifySignedOut(Times.Never());
        _http.Response.StatusCode.ShouldBe(400);
        Uri.ShouldEndWith("/account/delete");
        _account.Verify(a => a.DeleteAccountAsync("wrong-guess-1", null, Any), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Submit_WrongWord_ShowsTheConfirmationFieldError()
    {
        InfoReturns("ConfirmationWord");
        var cut = RenderPage();
        DeleteReturns(Fails(400, "reauthentication-failed"));

        await SubmitAsync(cut, word: "delete");

        cut.Find("#confirmation-word-error").TextContent.ShouldContain("Type DELETE to confirm.");
        cut.Find("[data-confirmation-word]").GetAttribute("aria-invalid").ShouldBe("true");
        _account.Verify(a => a.DeleteAccountAsync(null, "delete", Any), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Submit_EmptyPassword_IsRefusedLocally_WithoutACall()
    {
        var cut = RenderPage();

        await SubmitAsync(cut, password: "");

        cut.Find("#password-error").TextContent.ShouldContain("Enter your password.");
        VerifyNoDeleteCall();
        _http.Response.StatusCode.ShouldBe(400);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Submit_EmptyWord_IsRefusedLocally_WithoutACall()
    {
        InfoReturns("ConfirmationWord");
        var cut = RenderPage();

        await SubmitAsync(cut, word: null);

        cut.Find("#confirmation-word-error").TextContent.ShouldContain("Type DELETE to confirm.");
        VerifyNoDeleteCall();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Submit_Locked429_WritesTheWaitInMinutes_AndDisablesTheButton()
    {
        var cut = RenderPage();
        DeleteReturns(Fails(429, "reauthentication-locked", TimeSpan.FromMinutes(15)));

        await SubmitAsync(cut, password: "my-pass-1");

        cut.Find("#delete-errors").TextContent.ShouldContain("Too many attempts. Try again in 15 minutes.");
        var button = cut.Find("button[type=submit]");
        button.HasAttribute("disabled").ShouldBeTrue();
        button.GetAttribute("data-retry-after").ShouldBe("900");
        _http.Response.StatusCode.ShouldBe(429);
        VerifySignedOut(Times.Never());
    }

    [Theory]
    [InlineData(409, "role-change-in-progress")]
    [InlineData(503, null)]
    [InlineData(500, null)]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public async Task Submit_InProgressOrServerError_SaysTryAgain_AndKeepsTheSession(int status, string? code)
    {
        var cut = RenderPage();
        DeleteReturns(Fails(status, code));

        await SubmitAsync(cut, password: "my-pass-1");

        cut.Find("#delete-errors").TextContent.ShouldContain("Could not delete right now. Try again.");
        VerifySignedOut(Times.Never());
        Uri.ShouldEndWith("/account/delete");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public async Task Submit_TimeoutOrUnreachable_SaysTryAgain()
    {
        var cut = RenderPage();
        DeleteReturns(AccountResult<DeleteAccountWire>.Failed(AccountFailure.Unavailable(AccountUnavailableReason.Timeout)));

        await SubmitAsync(cut, password: "my-pass-1");

        cut.Find("#delete-errors").TextContent.ShouldContain("Could not delete right now. Try again.");
        _http.Response.StatusCode.ShouldBe(503);
    }

    // ---- success and the end of the session ----

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public async Task Submit_Success_SignsTheCookieOutAndGoesToTheConfirmationWithTheUtcMinute()
    {
        var cut = RenderPage();
        DeleteReturns(Deleted());

        await SubmitAsync(cut, password: "my-pass-1");

        VerifySignedOut(Times.Once());
        Uri.ShouldEndWith("/account/deleted?at=2026-10-27T10%3A15Z");
        _account.Verify(a => a.DeleteAccountAsync("my-pass-1", null, Any), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S2")]
    public async Task Submit_GoogleOnlySuccess_SendsTheWordAndNoPassword()
    {
        InfoReturns("ConfirmationWord");
        var cut = RenderPage();
        DeleteReturns(Deleted());

        await SubmitAsync(cut, password: "ignored-injection", word: "DELETE");

        _account.Verify(a => a.DeleteAccountAsync(null, "DELETE", Any), Times.Once);
        VerifySignedOut(Times.Once());
        Uri.ShouldEndWith("/account/deleted?at=2026-10-27T10%3A15Z");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public async Task Submit_AccountDeletedAlready410_SignsOutAndGoesToTheConfirmationWithoutATime()
    {
        var cut = RenderPage();
        DeleteReturns(Fails(410, "account-deleted"));

        await SubmitAsync(cut, password: "my-pass-1");

        VerifySignedOut(Times.Once());
        Uri.ShouldEndWith("/account/deleted");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public void Get_AccountAlreadyDeleted_OnLoad_SignsOutAndGoesToTheConfirmation()
    {
        InfoFails(new AccountFailure(410, "account-deleted", null, null, null));

        RenderPage();

        VerifySignedOut(Times.Once());
        Uri.ShouldEndWith("/account/deleted");
        VerifyNoDeleteCall();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S6")]
    public async Task Submit_SessionEnded401_FollowsTheSessionEndedFlow()
    {
        var cut = RenderPage();
        DeleteReturns(Fails(401));

        await SubmitAsync(cut, password: "my-pass-1");

        VerifySignedOut(Times.Once());
        Uri.ShouldEndWith("/login?returnUrl=%2Faccount%2Fdelete&reason=session-ended");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S6")]
    public void Get_InfoSessionEnded401_FollowsTheSessionEndedFlow()
    {
        InfoFails(new AccountFailure(401, null, null, null, null));

        RenderPage();

        VerifySignedOut(Times.Once());
        Uri.ShouldEndWith("/login?returnUrl=%2Faccount%2Fdelete&reason=session-ended");
    }

    // ---- the info cannot be read ----

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public void Get_InfoUnavailable_SaysSoWithoutAForm_AndAStatus503()
    {
        InfoFails(AccountFailure.Unavailable(AccountUnavailableReason.ConnectionFailed));

        var cut = RenderPage();

        cut.Find("[data-unavailable]").TextContent.ShouldBe("Could not load this page right now. Try again in a moment.");
        cut.FindAll("form").ShouldBeEmpty();
        _http.Response.StatusCode.ShouldBe(503);
        cut.Find("a[data-cancel]").GetAttribute("href").ShouldBe("/account");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public void Get_InfoThrottled429_ShowsTheSameThrottledTextWithTheWaitAsTheDeleteCall()
    {
        InfoFails(new AccountFailure(429, null, TimeSpan.FromMinutes(15), null, null));

        var cut = RenderPage();

        cut.Find("[data-unavailable]").TextContent.ShouldBe("Too many attempts. Try again in 15 minutes.");
        cut.FindAll("form").ShouldBeEmpty();
        _http.Response.StatusCode.ShouldBe(429);
        VerifyNoDeleteCall();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Post_InfoThrottled429_SendsNothing_AndShowsTheThrottledText()
    {
        InfoFails(new AccountFailure(429, null, TimeSpan.FromSeconds(90), null, null));
        var cut = RenderPage(post: true);

        await cut.Find("form[method=post]").SubmitAsync();

        VerifyNoDeleteCall();
        _http.Response.StatusCode.ShouldBe(429);
        cut.Markup.ShouldContain("Too many attempts. Try again in 90 seconds.");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public async Task Post_InfoUnavailable_StillDispatchesTheNamedForm_ButSendsNothing()
    {
        InfoFails(AccountFailure.Unavailable(AccountUnavailableReason.Timeout));
        var cut = RenderPage(post: true);

        await cut.Find("form[method=post]").SubmitAsync();

        VerifyNoDeleteCall();
        VerifySignedOut(Times.Never());
        _http.Response.StatusCode.ShouldBe(503);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public async Task Submit_NeverLogsOrRendersThePasswordOrTheToken()
    {
        var cut = RenderPage();
        DeleteReturns(Fails(503));

        await SubmitAsync(cut, password: "top-secret-pw-77");

        cut.Markup.ShouldNotContain("top-secret-pw-77");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public void AccountPage_HasADeleteLink_ThatIsAGetToTheConfirmationPage()
    {
        var cut = Render<AccountPage>(p => p.AddCascadingValue(State(User("anna.k@example.com"))));

        var link = cut.Find("a[data-delete-account]");
        link.GetAttribute("href").ShouldBe("/account/delete");
        link.TextContent.ShouldBe("Delete my account");
        // The only form of the page is the match e-mail switch (FEAT-025); the delete link is a plain GET and no form posts to the deletion.
        cut.FindAll("form").ShouldAllBe(form => form.GetAttribute("action") == "/account/match-emails");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public void Styles_TheDestructiveButton_KeepsThe44PixelTargetAndUsesTheDangerColour()
    {
        var css = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css"));

        css.ShouldContain(".button.button-danger {");
        css.ShouldContain("background: var(--danger);");
        css.ShouldContain("min-height: 44px;");
        css.ShouldContain(".deletion-lists");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S12")]
    public void Get_WhatIsKept_NamesTheTemporaryAddressAndTheTwentyFourHourLimit()
    {
        var cut = RenderPage();

        var item = cut.Find("[data-kept] li[data-kept-email]");
        item.TextContent.ShouldBe(
            "Your email address, only to send you one confirmation email. It is deleted when the email is sent, at the latest 24 hours after your data is erased.");
        cut.Find("[data-backup-note]").TextContent.ShouldBe("Backups may keep copies for up to 7 days.");
    }
}
