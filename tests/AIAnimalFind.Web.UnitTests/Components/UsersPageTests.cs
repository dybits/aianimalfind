using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Auth.Users;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using UsersPage = AIAnimalFind.Web.Components.Pages.Admin.Users;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The role management page: list, search, paging, confirm step, every refusal, self revoke, last Admin, crafted forms.</summary>
public sealed class UsersPageTests : WebTestContext
{
    // The id of the signed-in Admin built by WebTestContext.User.
    private static readonly Guid _me = Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");
    private static readonly Guid _anna = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _pavel = Guid.Parse("6f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _mark = Guid.Parse("7f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");

    private readonly Mock<IAuthUsersClient> _users = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();
    private List<UserSummaryWire> _list = [];
    private int _total = -1;

    public UsersPageTests()
    {
        Services.AddSingleton(_users.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.User = User("admin@example.com", "Admin");
        _http.Request.ContentType = "application/x-www-form-urlencoded";
        _http.Request.Form = new FormCollection([]);

        // The default list; the count of Admins comes from the "Admin" filter call without a search (page size 1).
        _users.Setup(u => u.ListAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), Any))
            .ReturnsAsync((string? _, string? role, int page, int size, CancellationToken _) => UsersResult<UserPageWire>.Success(
                new UserPageWire([.. _list], page, size, role == "Admin" && size == 1 ? AdminCount() : (_total >= 0 ? _total : _list.Count))));
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    private int AdminCount() => _list.Count(u => (u.Roles ?? []).Contains("Admin"));

    private static UserSummaryWire Anna(params string[] roles) =>
        new(_anna, "anna.k@gmail.com", roles.Length == 0 ? ["User"] : ["User", .. roles], "Eligible", ["Google"], new DateTimeOffset(2026, 10, 1, 10, 0, 0, TimeSpan.Zero));

    private static UserSummaryWire Pavel() =>
        new(_pavel, "pavel@example.com", ["User"], "EmailNotVerified", ["Password"], new DateTimeOffset(2026, 10, 2, 10, 0, 0, TimeSpan.Zero));

    private static UserSummaryWire Mark(params string[] roles) =>
        new(_mark, "mark@gmail.com", ["User", .. roles], "Eligible", ["Google"], new DateTimeOffset(2026, 10, 3, 10, 0, 0, TimeSpan.Zero));

    private static UserSummaryWire Me(params string[] roles) =>
        new(_me, "admin@example.com", ["User", .. roles], "Eligible", ["Google"], new DateTimeOffset(2026, 9, 1, 10, 0, 0, TimeSpan.Zero));

    private static UsersFailure Failure(int status, string? code = null, TimeSpan? retryAfter = null) => new(status, code, retryAfter, null, null);

    private IRenderedComponent<UsersPage> RenderPage(string query = "")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/admin/users" + query);
        return Render<UsersPage>(p => p.AddCascadingValue(_http));
    }

    private static string Confirm(string action, string role, Guid id) => $"?confirm={action}%3A{role}%3A{id:D}";

    private static RoleChangeInput FormModel(IRenderedComponent<UsersPage> cut) =>
        typeof(UsersPage).GetProperty("ChangeInput", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<RoleChangeInput>();

    private static async Task PostAsync(IRenderedComponent<UsersPage> cut, string? userId, string? action, string? role)
    {
        var model = FormModel(cut);
        model.UserId = userId;
        model.Action = action;
        model.Role = role;
        await cut.Find("form[method=post]").SubmitAsync();
    }

    private void GrantReturns(Guid id, string role, Action? then = null) =>
        _users.Setup(u => u.GrantAsync(id, role, Any)).ReturnsAsync(() =>
        {
            then?.Invoke();
            return UsersResult<UserRolesWire>.Success(new UserRolesWire(id, ["User", role]));
        });

    private void RevokeReturns(Guid id, string role, Action? then = null) =>
        _users.Setup(u => u.RevokeAsync(id, role, Any)).ReturnsAsync(() =>
        {
            then?.Invoke();
            return UsersResult<UserRolesWire>.Success(new UserRolesWire(id, ["User"]));
        });

    private void ListFails(UsersFailure failure) =>
        _users.Setup(u => u.ListAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), Any))
            .ReturnsAsync(UsersResult<UserPageWire>.Failed(failure));

    private void VerifyNoChangeCalls()
    {
        _users.Verify(u => u.GrantAsync(It.IsAny<Guid>(), It.IsAny<string>(), Any), Times.Never);
        _users.Verify(u => u.RevokeAsync(It.IsAny<Guid>(), It.IsAny<string>(), Any), Times.Never);
    }

    // ---- list, search, paging ----

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S1")]
    public void List_ShowsEveryField_AndTheTotal()
    {
        _list = [Anna("Moderator"), Pavel()];

        var cut = RenderPage("?q=anna");

        var cards = cut.FindAll("[data-user]");
        cards.Count.ShouldBe(2);
        cards[0].QuerySelector("[data-user-email]")!.TextContent.ShouldBe("anna.k@gmail.com");
        cards[0].QuerySelector("[data-user-roles]")!.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ShouldBe(["User", "Moderator"]);
        cards[0].QuerySelector("[data-user-methods]")!.TextContent.ShouldBe("Google");
        cards[0].QuerySelector("[data-user-eligibility]")!.GetAttribute("data-user-eligibility").ShouldBe("Eligible");
        cards[0].QuerySelector("[data-user-eligibility]")!.TextContent.ShouldBe("Can be granted");
        cards[0].TextContent.ShouldContain("1 October 2026");
        cards[1].QuerySelector("[data-user-eligibility]")!.GetAttribute("data-user-eligibility").ShouldBe("EmailNotVerified");
        cards[1].QuerySelector("[data-user-eligibility]")!.TextContent.ShouldBe("Not possible: e-mail not verified");
        cards[0].TextContent.ShouldContain("Staff roles");
        cards[1].QuerySelector("[data-user-methods]")!.TextContent.ShouldBe("Password");
        cut.Find("[data-users-total]").TextContent.ShouldBe("2 users");
        _users.Verify(u => u.ListAsync("anna", null, 1, 20, Any), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S11")]
    public void Unfiltered_ReadsTheFirstPageOfTwenty_WithoutAnyFilter()
    {
        _list = [Anna()];

        var cut = RenderPage();

        _users.Verify(u => u.ListAsync(null, null, 1, 20, Any), Times.Once);
        cut.Find("select[name=role] option[selected]").GetAttribute("value").ShouldBe("All");
        cut.Find("label[for=users-role]").TextContent.ShouldBe("Role");
        cut.Find("label[for=users-q]").TextContent.ShouldBe("Search by email");
        cut.Find("#users-q").GetAttribute("type").ShouldBe("search");
    }

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S11")]
    [InlineData("?role=Moderator", "Moderator")]
    [InlineData("?role=Admin", "Admin")]
    [InlineData("?role=admin", "Admin")]
    public void RoleFilter_IsSentToAuth_AndSelected(string query, string role)
    {
        _list = [Anna(role)];

        var cut = RenderPage(query);

        _users.Verify(u => u.ListAsync(null, role, 1, 20, Any), Times.AtLeastOnce);
        cut.Find("select[name=role] option[selected]").GetAttribute("value").ShouldBe(role);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S11")]
    public void UnknownRoleFilter_IsTreatedAsAll()
    {
        _list = [Anna()];

        RenderPage("?role=root");

        _users.Verify(u => u.ListAsync(null, null, 1, 20, Any), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S1")]
    public void Paging_MiddlePage_HasPreviousAndNext_KeepingSearchAndRole()
    {
        _list = [.. Enumerable.Range(0, 20).Select(_ => Anna())];
        _total = 45;

        var cut = RenderPage("?q=anna&role=Moderator&page=2");

        _users.Verify(u => u.ListAsync("anna", "Moderator", 2, 20, Any), Times.Once);
        cut.Find("[data-prev]").GetAttribute("href").ShouldBe("/admin/users?q=anna&role=Moderator");
        cut.Find("[data-next]").GetAttribute("href").ShouldBe("/admin/users?q=anna&role=Moderator&page=3");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S1")]
    public void Paging_FirstAndLastPage_HaveOnlyTheLinkThatMakesSense()
    {
        _list = [.. Enumerable.Range(0, 20).Select(_ => Anna())];
        _total = 25;

        var first = RenderPage();
        first.FindAll("[data-prev]").ShouldBeEmpty();
        first.Find("[data-next]").GetAttribute("href").ShouldBe("/admin/users?page=2");

        var last = RenderPage("?page=2");
        last.Find("[data-prev]").GetAttribute("href").ShouldBe("/admin/users");
        last.FindAll("[data-next]").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("?page=abc", 1)]
    [InlineData("?page=-4", 1)]
    [InlineData("?page=99999", 1000)]
    public void Page_IsClamped_BeforeAnyCall(string query, int expected)
    {
        _list = [Anna()];

        RenderPage(query);

        _users.Verify(u => u.ListAsync(null, null, expected, 20, Any), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S10")]
    public void Empty_WithASearch_SaysSoAndOffersToClearIt()
    {
        _list = [];

        var cut = RenderPage("?q=zzzz%40nowhere.test&role=Admin");

        cut.Find("[data-users-empty]").TextContent.ShouldBe("No users found for that email");
        cut.Find("[data-clear-search]").GetAttribute("href").ShouldBe("/admin/users?role=Admin");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S10")]
    public void Empty_WithoutASearch_HasNoClearLink()
    {
        _list = [];

        var cut = RenderPage("?role=Moderator");

        cut.Find("[data-users-empty]").TextContent.ShouldBe("No users found");
        cut.FindAll("[data-clear-search]").ShouldBeEmpty();
    }

    // ---- search validation ----

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S9")]
    [InlineData("?q=an")]
    [InlineData("?q=%20a%20")]
    public void ShortSearch_SaysSo_AndMakesNoCall(string query)
    {
        var cut = RenderPage(query);

        cut.Find("[data-query-error]").TextContent.ShouldBe("Enter at least 3 characters of the email");
        _users.VerifyNoOtherCalls();
        cut.FindAll("[data-user]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S9")]
    public void LongSearch_SaysSo_AndMakesNoCall()
    {
        var cut = RenderPage("?q=" + new string('a', 255));

        cut.Find("[data-query-error]").TextContent.ShouldBe("Email is too long (max 254 characters)");
        _users.VerifyNoOtherCalls();
        cut.Find("#users-q").GetAttribute("aria-invalid").ShouldBe("true");
    }

    // ---- row actions ----

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S2")]
    public void Row_GoogleUserWithoutRoles_OffersBothGrants_AsPlainLinks()
    {
        _list = [Anna()];

        var cut = RenderPage("?q=anna");

        cut.Find("[data-action=grant-Moderator]").GetAttribute("href").ShouldBe($"/admin/users?q=anna&confirm=grant%3AModerator%3A{_anna:D}#confirm");
        cut.Find("[data-action=grant-Admin]").GetAttribute("href").ShouldBe($"/admin/users?q=anna&confirm=grant%3AAdmin%3A{_anna:D}#confirm");
        cut.FindAll("[data-action^=revoke]").ShouldBeEmpty();
        cut.FindAll("[data-not-eligible]").ShouldBeEmpty();
        cut.FindAll("form[method=post]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S2")]
    public void Row_Moderator_OffersRevokeModeratorAndGrantAdmin()
    {
        _list = [Anna("Moderator")];

        var cut = RenderPage();

        cut.FindAll("[data-user] a.button").Select(a => a.GetAttribute("data-action")).ShouldBe(["revoke-Moderator", "grant-Admin"]);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S4")]
    public void Row_Admin_OffersRevokeAdminOnly_NeverAModeratorGrant()
    {
        _list = [Mark("Admin"), Me("Admin")];

        var cut = RenderPage();

        foreach (var card in cut.FindAll("[data-user]"))
        {
            card.QuerySelectorAll("[data-action]").Select(a => a.GetAttribute("data-action")).ShouldBe(["revoke-Admin"]);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S7")]
    [Trait("AC", "FEAT-030/US-2/S1")]
    public void Row_UnverifiedPasswordUser_HasNoGrantButtons_AndTheVerificationHint()
    {
        _list = [Pavel()];

        var cut = RenderPage();

        cut.FindAll("[data-action]").ShouldBeEmpty();
        cut.Find("[data-user-eligibility]").GetAttribute("data-user-eligibility").ShouldBe("EmailNotVerified");
        cut.Find("[data-not-eligible]").TextContent.ShouldBe("Cannot be promoted until the user opens the verification link we sent (they can ask for a new one after signing in).");
    }

    [Theory]
    [Trait("AC", "FEAT-030/US-1/S4")]
    [Trait("AC", "FEAT-030/US-2/S1")]
    [InlineData("GoogleEmailNotAuthoritative", "Not possible: Google does not vouch for this address", "Cannot be promoted: this account was created with Google from an address Google does not vouch for (not Gmail and not the organisation's own Google Workspace domain).")]
    [InlineData("SomethingNew", "Not possible right now", "Cannot be promoted right now. Reload the page.")]
    [InlineData(null, "Not possible right now", "Cannot be promoted right now. Reload the page.")]
    public void Row_NonAuthoritativeOrUnknownState_HasNoGrantButtons_AndItsOwnText(string? state, string label, string hint)
    {
        _list = [Pavel() with { StaffEligibility = state }];

        var cut = RenderPage();

        cut.FindAll("[data-action]").ShouldBeEmpty();
        cut.Find("[data-user-eligibility]").TextContent.ShouldBe(label);
        cut.Find("[data-user-eligibility]").GetAttribute("data-user-eligibility").ShouldBe(state is null or "SomethingNew" ? "Unknown" : state);
        cut.Find("[data-not-eligible]").TextContent.ShouldBe(hint);
    }

    [Theory]
    [Trait("AC", "FEAT-030/SEC-030-01")]
    [InlineData("Eligible", "Password", true)]
    [InlineData("Eligible", "Google", false)]
    [InlineData("EmailNotVerified", "Password", false)]
    [InlineData("GoogleEmailNotAuthoritative", "Google", false)]
    public void Row_SignInCheckHint_OnlyForAnEligibleAccountWithAPassword(string state, string method, bool shown)
    {
        _list = [Anna() with { StaffEligibility = state, SignInMethods = [method] }];

        var cut = RenderPage();

        cut.FindAll("[data-signin-check]").Count.ShouldBe(shown ? 1 : 0);
        if (shown)
        {
            cut.Find("[data-signin-check]").TextContent.ShouldBe("Make sure the person can sign in to this account before granting a staff role.");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-030/SEC-030-01")]
    public void Row_SignInCheckHint_NotShownWhenNoGrantIsOffered()
    {
        _list = [Anna("Admin") with { SignInMethods = ["Password", "Google"] }];

        var cut = RenderPage();

        cut.FindAll("[data-signin-check]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-030/US-1/S1")]
    public void Row_VerifiedPasswordUser_OffersBothGrantsAndNoHint()
    {
        _list = [Anna() with { SignInMethods = ["Password"] }];

        var cut = RenderPage();

        cut.FindAll("[data-action]").Select(a => a.GetAttribute("data-action")).ShouldBe(["grant-Moderator", "grant-Admin"]);
        cut.FindAll("[data-not-eligible]").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("data-user-google");
    }

    [Fact]
    [Trait("AC", "FEAT-030/US-2/S1")]
    [Trait("AC", "FEAT-030/US-1/S8")]
    public void Rows_ThreeStates_ShowTextStatusEachAndGrantButtonsOnlyOnTheEligibleOne()
    {
        var google = Pavel() with { StaffEligibility = "GoogleEmailNotAuthoritative", SignInMethods = ["Google"] };
        _list = [Anna() with { SignInMethods = ["Password"] }, Pavel(), google];

        var cut = RenderPage();

        var cards = cut.FindAll("[data-user]");
        cards.Select(card => card.QuerySelector("[data-user-eligibility]")!.TextContent).ShouldBe(
            ["Can be granted", "Not possible: e-mail not verified", "Not possible: Google does not vouch for this address"]);
        cards.Select(card => card.QuerySelectorAll("[data-action]").Length).ShouldBe([2, 0, 0]);
        cards.Select(card => card.QuerySelector("[data-user-methods]")!.TextContent).ShouldBe(["Password", "Password", "Google"]);
    }

    [Fact]
    [Trait("AC", "FEAT-030/US-1/S4")]
    public void Row_NotEligibleHolderOfARole_StillOffersRevoke()
    {
        _list = [Pavel() with { Roles = ["User", "Moderator"] }];

        var cut = RenderPage();

        cut.FindAll("[data-action]").Select(a => a.GetAttribute("data-action")).ShouldBe(["revoke-Moderator"]);
    }

    // ---- confirm step ----

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S2")]
    public void Confirm_ForAUserOfTheList_ShowsTheQuestion_TheFormAndCancel()
    {
        _list = [Anna(), Pavel()];

        var cut = RenderPage(Confirm("grant", "Moderator", _anna));

        var panel = cut.Find("#confirm[data-confirm]");
        panel.QuerySelector("h2")!.TextContent.ShouldBe("Grant Moderator to anna.k@gmail.com?");
        var form = panel.QuerySelector("form")!;
        form.GetAttribute("method").ShouldBe("post");
        form.GetAttribute("action").ShouldBe("/admin/users");
        form.QuerySelector("button[type=submit]")!.TextContent.ShouldBe("Grant Moderator");
        form.QuerySelector("input[name='ChangeInput.UserId']")!.GetAttribute("value").ShouldBe(_anna.ToString("D"));
        form.QuerySelector("input[name='ChangeInput.Action']")!.GetAttribute("value").ShouldBe("grant");
        form.QuerySelector("input[name='ChangeInput.Role']")!.GetAttribute("value").ShouldBe("Moderator");
        panel.QuerySelector("a.button")!.TextContent.ShouldBe("Cancel");
        panel.QuerySelector("a.button")!.GetAttribute("href").ShouldBe("/admin/users");
        cut.FindAll("[data-confirm]").Count.ShouldBe(1);
        _users.Verify(u => u.ListAsync(null, null, 1, 20, Any), Times.Once);
        VerifyNoChangeCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S2")]
    public void Confirm_FormActionDropsConfirm_ButKeepsSearchRoleAndPage()
    {
        _list = [Anna()];

        var cut = RenderPage("?q=anna&role=Moderator&page=1&confirm=grant%3AAdmin%3A" + _anna.ToString("D"));

        cut.Find("form[method=post]").GetAttribute("action").ShouldBe("/admin/users?q=anna&role=Moderator");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S8")]
    public void Confirm_ForAUserNotInTheList_ShowsNoFormAndSaysSearchAgain()
    {
        _list = [Pavel()];

        var cut = RenderPage(Confirm("revoke", "Moderator", _anna));

        cut.FindAll("[data-confirm]").ShouldBeEmpty();
        cut.FindAll("form[method=post]").ShouldBeEmpty();
        cut.Find("[data-role-result]").TextContent.ShouldBe("User not found in this list, search again");
    }

    [Theory]
    [Trait("AC", "FEAT-009/US-2/S3")]
    [InlineData("?confirm=delete%3AModerator%3A5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10")]
    [InlineData("?confirm=grant%3AUser%3A5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10")]
    [InlineData("?confirm=grant%3AModerator%3Anope")]
    [InlineData("?confirm=grant%3Amoderator%3A5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10")]
    public void Confirm_Crafted_ShowsNoPanel(string query)
    {
        _list = [Anna()];

        var cut = RenderPage(query);

        cut.FindAll("[data-confirm]").ShouldBeEmpty();
        cut.FindAll("form[method=post]").ShouldBeEmpty();
    }

    // ---- grant ----

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S2")]
    public async Task Grant_Moderator_CallsAuthOnce_SaysSo_AndRefreshesTheRoles()
    {
        _list = [Anna()];
        GrantReturns(_anna, "Moderator", () => _list = [Anna("Moderator")]);
        var cut = RenderPage("?q=anna" + Confirm("grant", "Moderator", _anna).Replace('?', '&'));

        await PostAsync(cut, _anna.ToString("D"), "grant", "Moderator");

        _users.Verify(u => u.GrantAsync(_anna, "Moderator", Any), Times.Once);
        cut.Find("[data-role-result]").TextContent.ShouldBe("Moderator granted to anna.k@gmail.com. They will see it at their next sign-in or session refresh (within 15 minutes at most).");
        cut.Find("[data-role-result]").GetAttribute("role").ShouldBe("status");
        cut.Find("[data-user-roles]").TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ShouldBe(["User", "Moderator"]);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S4")]
    public async Task Grant_Admin_ShowsUserAdmin_AndNeverAsksForModerator()
    {
        _list = [Mark()];
        GrantReturns(_mark, "Admin", () => _list = [Mark("Admin")]);
        var cut = RenderPage(Confirm("grant", "Admin", _mark));

        await PostAsync(cut, _mark.ToString("D"), "grant", "Admin");

        _users.Verify(u => u.GrantAsync(_mark, "Admin", Any), Times.Once);
        _users.Verify(u => u.GrantAsync(It.IsAny<Guid>(), "Moderator", Any), Times.Never);
        cut.Find("[data-user-roles]").TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ShouldBe(["User", "Admin"]);
        cut.FindAll("[data-action=grant-Moderator]").ShouldBeEmpty();
        cut.Find("[data-role-result]").TextContent.ShouldStartWith("Admin granted to mark@gmail.com.");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S7")]
    public async Task Grant_ToAPasswordOnlyUser_ShowsTheAuthRefusalText_AndChangesNothing()
    {
        _list = [Pavel()];
        _users.Setup(u => u.GrantAsync(_pavel, "Moderator", Any)).ReturnsAsync(UsersResult<UserRolesWire>.Failed(Failure(409, "role-not-eligible")));
        var cut = RenderPage(Confirm("grant", "Moderator", _pavel));

        await PostAsync(cut, _pavel.ToString("D"), "grant", "Moderator");

        var result = cut.Find("[data-role-result]");
        result.TextContent.ShouldBe("This user cannot be promoted: their e-mail address is not proven. The list has been reloaded.");
        result.GetAttribute("role").ShouldBe("alert");
        cut.Find("[data-user-roles]").TextContent.ShouldNotContain("Moderator");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S2")]
    public async Task Success_EmailComesFromTheList_NotFromTheForm_AndFallsBackToTheUser()
    {
        _list = [Anna()];
        GrantReturns(_anna, "Moderator");
        var cut = RenderPage(Confirm("grant", "Moderator", _anna));

        // The form carries only ids and words; there is no email field that could be tampered with.
        cut.FindAll("form input[type=hidden]").Select(i => i.GetAttribute("name")).Where(n => n is not null && n.StartsWith("ChangeInput", StringComparison.Ordinal))
            .ShouldBe(["ChangeInput.UserId", "ChangeInput.Action", "ChangeInput.Role"]);

        _list = [Pavel()];
        await PostAsync(cut, _anna.ToString("D"), "grant", "Moderator");

        cut.Find("[data-role-result]").TextContent.ShouldStartWith("Moderator granted to the user. ");
        cut.Markup.ShouldNotContain("anna.k@gmail.com");
    }

    // ---- revoke ----

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S3")]
    public async Task Revoke_Moderator_SaysTheNeutralText_AndRefreshesTheRoles()
    {
        _list = [Anna("Moderator")];
        RevokeReturns(_anna, "Moderator", () => _list = [Anna()]);
        var cut = RenderPage(Confirm("revoke", "Moderator", _anna));

        await PostAsync(cut, _anna.ToString("D"), "revoke", "Moderator");

        _users.Verify(u => u.RevokeAsync(_anna, "Moderator", Any), Times.Once);
        cut.Find("[data-role-result]").TextContent.ShouldBe("anna.k@gmail.com no longer has Moderator. Their sessions were ended if they held it.");
        cut.Find("[data-user-roles]").TextContent.ShouldNotContain("Moderator");
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S8")]
    public async Task Revoke_AlreadyGone_ReadsTheSame_AndTheListIsRefreshed()
    {
        // Another Admin revoked it first: Auth answers 200 like for an applied revoke.
        _list = [Anna("Moderator")];
        RevokeReturns(_anna, "Moderator", () => _list = [Anna()]);
        var cut = RenderPage(Confirm("revoke", "Moderator", _anna));
        _list = [Anna()];

        await PostAsync(cut, _anna.ToString("D"), "revoke", "Moderator");

        cut.Find("[data-role-result]").TextContent.ShouldBe("anna.k@gmail.com no longer has Moderator. Their sessions were ended if they held it.");
        cut.Find("[data-role-result]").GetAttribute("role").ShouldBe("status");
        cut.Find("[data-user-roles]").TextContent.ShouldNotContain("Moderator");
    }

    // ---- self revoke and last Admin ----

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S6")]
    public void OwnAdminRevoke_Confirm_WarnsFirst()
    {
        _list = [Me("Admin"), Mark("Admin")];

        var cut = RenderPage(Confirm("revoke", "Admin", _me));

        cut.Find("[data-own-warning]").TextContent.ShouldBe("You will lose Admin access and be signed out.");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S6")]
    public void OwnModeratorRevoke_Confirm_WarnsAboutTheSignOut()
    {
        _list = [Me("Moderator", "Admin")];

        var cut = RenderPage(Confirm("revoke", "Moderator", _me));

        cut.Find("[data-own-warning]").TextContent.ShouldBe("You will be signed out.");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S6")]
    public void OtherUsersRevoke_Confirm_HasNoOwnWarning()
    {
        _list = [Me("Admin"), Mark("Admin")];

        var cut = RenderPage(Confirm("revoke", "Admin", _mark));

        cut.FindAll("[data-own-warning]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S6")]
    public async Task OwnAdminRevoke_WithAnotherAdmin_SignsOutAndGoesToSignIn_WithoutReadingTheListAgain()
    {
        _list = [Me("Admin"), Mark("Admin")];
        RevokeReturns(_me, "Admin");
        var cut = RenderPage(Confirm("revoke", "Admin", _me));
        _users.Invocations.Clear();

        await PostAsync(cut, _me.ToString("D"), "revoke", "Admin");

        _users.Verify(u => u.RevokeAsync(_me, "Admin", Any), Times.Once);
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), SessionCookie.Scheme, It.IsAny<AuthenticationProperties>()), Times.Once);
        Uri.ShouldEndWith("/login?reason=session-ended");
        _users.Verify(u => u.ListAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), Any), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S5")]
    public async Task LastAdminRevoke_409_ShowsTheMessage_StaysSignedIn_AndRereadsTheList()
    {
        _list = [Me("Admin")];
        _users.Setup(u => u.RevokeAsync(_me, "Admin", Any)).ReturnsAsync(UsersResult<UserRolesWire>.Failed(Failure(409, "last-admin")));
        var cut = RenderPage(Confirm("revoke", "Admin", _me));
        _users.Invocations.Clear();

        await PostAsync(cut, _me.ToString("D"), "revoke", "Admin");

        cut.Find("[data-role-result]").TextContent.ShouldBe("The last Admin cannot be removed.");
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties>()), Times.Never);
        _users.Verify(u => u.ListAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), Any), Times.AtLeastOnce);
        cut.Find("[data-user-roles]").TextContent.ShouldContain("Admin");
        Uri.ShouldNotContain("/login");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S5")]
    public void LastAdmin_RevokeButtonIsDisabled_WithTheExplanation()
    {
        _list = [Me("Admin"), Anna()];

        var cut = RenderPage();

        var button = cut.Find("[data-revoke-disabled]");
        button.HasAttribute("disabled").ShouldBeTrue();
        button.TextContent.ShouldBe("Revoke Admin");
        var described = cut.Find("#" + button.GetAttribute("aria-describedby"));
        described.TextContent.ShouldBe("The last Admin cannot be removed.");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S5")]
    public void TwoAdmins_RevokeButtonsAreEnabledLinks()
    {
        _list = [Me("Admin"), Mark("Admin")];

        var cut = RenderPage();

        cut.FindAll("[data-revoke-disabled]").ShouldBeEmpty();
        cut.FindAll("[data-action=revoke-Admin]").Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S5")]
    public void AdminCountCallFails_TheButtonStaysEnabled_AndThePageStillWorks()
    {
        _list = [Me("Admin")];
        _users.Setup(u => u.ListAsync(null, "Admin", 1, 1, Any)).ReturnsAsync(UsersResult<UserPageWire>.Failed(Failure(429)));

        var cut = RenderPage();

        cut.FindAll("[data-revoke-disabled]").ShouldBeEmpty();
        cut.Find("[data-action=revoke-Admin]").ShouldNotBeNull();
        cut.FindAll("[data-user]").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S5")]
    public void AdminFilterWithoutSearch_ReusesItsTotal_NoExtraCall()
    {
        _list = [Me("Admin")];

        var cut = RenderPage("?role=Admin");

        _users.Verify(u => u.ListAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), Any), Times.Once);
        cut.FindAll("[data-revoke-disabled]").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S5")]
    public void AdminFilterWithASearch_CountsAllAdminsWithOneExtraCall()
    {
        _list = [Me("Admin")];

        RenderPage("?q=admin&role=Admin");

        _users.Verify(u => u.ListAsync("admin", "Admin", 1, 20, Any), Times.Once);
        _users.Verify(u => u.ListAsync(null, "Admin", 1, 1, Any), Times.Once);
    }

    [Fact]
    public void NoAdminRowOnThePage_MeansNoExtraCall()
    {
        _list = [Anna("Moderator")];

        RenderPage();

        _users.Verify(u => u.ListAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), Any), Times.Once);
    }

    // ---- other refusals ----

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S3")]
    public async Task Revoke_UserGone_404_SaysSo_AndRereadsTheList()
    {
        _list = [Anna("Moderator")];
        _users.Setup(u => u.RevokeAsync(_anna, "Moderator", Any)).ReturnsAsync(UsersResult<UserRolesWire>.Failed(Failure(404)));
        var cut = RenderPage(Confirm("revoke", "Moderator", _anna));
        _list = [];

        await PostAsync(cut, _anna.ToString("D"), "revoke", "Moderator");

        cut.Find("[data-role-result]").TextContent.ShouldBe("That user no longer exists.");
        cut.FindAll("[data-user]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S8")]
    public async Task Change_409InProgress_SaysTryAgain()
    {
        _list = [Anna()];
        _users.Setup(u => u.GrantAsync(_anna, "Admin", Any)).ReturnsAsync(UsersResult<UserRolesWire>.Failed(Failure(409, "role-change-in-progress")));
        var cut = RenderPage(Confirm("grant", "Admin", _anna));

        await PostAsync(cut, _anna.ToString("D"), "grant", "Admin");

        cut.Find("[data-role-result]").TextContent.ShouldBe("Another role change is in progress. Try again.");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S13")]
    public async Task Change_429_ShowsTheWait_AndNeverSuccess()
    {
        _list = [Anna()];
        _users.Setup(u => u.GrantAsync(_anna, "Moderator", Any)).ReturnsAsync(UsersResult<UserRolesWire>.Failed(Failure(429, retryAfter: TimeSpan.FromSeconds(30))));
        var cut = RenderPage(Confirm("grant", "Moderator", _anna));

        await PostAsync(cut, _anna.ToString("D"), "grant", "Moderator");

        cut.Find("[data-role-result]").TextContent.ShouldBe("Too many requests, wait a moment. Try again in 30 seconds.");
        cut.Find("[data-role-result]").GetAttribute("data-kind").ShouldBe("error");
        _http.Response.StatusCode.ShouldBe(429);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S13")]
    public async Task Change_Timeout_Gives503_AndTheUnavailableText_WithoutDetails()
    {
        _list = [Anna()];
        _users.Setup(u => u.GrantAsync(_anna, "Moderator", Any)).ReturnsAsync(UsersResult<UserRolesWire>.Failed(UsersFailure.Unavailable(UsersUnavailableReason.Timeout, null, "00-trace")));
        var cut = RenderPage(Confirm("grant", "Moderator", _anna));

        await PostAsync(cut, _anna.ToString("D"), "grant", "Moderator");

        cut.Find("[data-role-result]").TextContent.ShouldBe("Temporarily unavailable, try again.");
        cut.Markup.ShouldNotContain("00-trace");
        cut.Markup.ShouldNotContain("Exception");
        _http.Response.StatusCode.ShouldBe(503);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S13")]
    public void List_Timeout_Gives503_AndTheUnavailableText()
    {
        ListFails(UsersFailure.Unavailable(UsersUnavailableReason.Timeout));

        var cut = RenderPage();

        cut.Find("[data-role-result]").TextContent.ShouldBe("Temporarily unavailable, try again.");
        cut.FindAll("[data-user]").ShouldBeEmpty();
        _http.Response.StatusCode.ShouldBe(503);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S13")]
    public void List_429_ShowsTheWait_With429()
    {
        ListFails(Failure(429, retryAfter: TimeSpan.FromSeconds(5)));

        var cut = RenderPage();

        cut.Find("[data-role-result]").TextContent.ShouldBe("Too many requests, wait a moment. Try again in 5 seconds.");
        _http.Response.StatusCode.ShouldBe(429);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S13")]
    public void List_400_ShowsTheGenericSearchText()
    {
        ListFails(Failure(400));

        RenderPage().Find("[data-role-result]").TextContent.ShouldBe("Check the search and try again");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S12")]
    public void List_401_EndsTheSession_AndGoesToSignInWithAWayBack()
    {
        ListFails(Failure(401));

        var cut = RenderPage("?q=anna&role=Admin");

        Uri.ShouldEndWith("/login?returnUrl=%2Fadmin%2Fusers%3Fq%3Danna%26role%3DAdmin&reason=session-ended");
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), SessionCookie.Scheme, It.IsAny<AuthenticationProperties>()), Times.Once);
        cut.FindAll("[data-user]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S12")]
    public void List_403_GoesToAccessDenied_AndShowsNoUserData()
    {
        ListFails(Failure(403));

        var cut = RenderPage();

        Uri.ShouldEndWith("/access-denied");
        cut.FindAll("[data-user]").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("@");
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties>()), Times.Never);
    }

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S12")]
    [InlineData(401, "/login?returnUrl=")]
    [InlineData(403, "/access-denied")]
    public async Task Change_401And403_Navigate(int status, string expected)
    {
        _list = [Anna()];
        _users.Setup(u => u.GrantAsync(_anna, "Moderator", Any)).ReturnsAsync(UsersResult<UserRolesWire>.Failed(Failure(status)));
        var cut = RenderPage(Confirm("grant", "Moderator", _anna));

        await PostAsync(cut, _anna.ToString("D"), "grant", "Moderator");

        Uri.ShouldContain(expected);
    }

    // ---- crafted forms ----

    [Theory]
    [Trait("AC", "FEAT-009/US-2/S3")]
    [InlineData("not-a-guid", "grant", "Moderator")]
    [InlineData("00000000-0000-0000-0000-000000000000", "grant", "Moderator")]
    [InlineData("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10", "delete", "Moderator")]
    [InlineData("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10", "grant", "User")]
    [InlineData("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10", "grant", "moderator")]
    [InlineData("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10", null, "Admin")]
    [InlineData(null, "revoke", "Admin")]
    public async Task CraftedForm_IsRefused_WithoutAnyChangeCall(string? userId, string? action, string? role)
    {
        _list = [Anna()];
        var cut = RenderPage(Confirm("grant", "Moderator", _anna));

        await PostAsync(cut, userId, action, role);

        cut.Find("[data-role-result]").TextContent.ShouldBe("That request was not valid");
        VerifyNoChangeCalls();
        _http.Response.StatusCode.ShouldBe(400);
    }

    // ---- encoding and markup ----

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S1")]
    public void HostileEmailAndUnknownRoles_AreEncoded()
    {
        _list =
        [
            new UserSummaryWire(_anna, "<script>alert(1)</script>@e.com", ["User", "<b>Evil</b>"], "Eligible", ["<i>x</i>"], DateTimeOffset.UnixEpoch),
        ];

        var cut = RenderPage();

        cut.FindAll("script").ShouldBeEmpty();
        cut.FindAll("b").ShouldBeEmpty();
        cut.FindAll("i").ShouldBeEmpty();
        cut.Find("[data-user-email]").TextContent.ShouldBe("<script>alert(1)</script>@e.com");
        cut.Markup.ShouldContain("&lt;b&gt;Evil&lt;/b&gt;");
    }

    [Fact]
    public void SearchText_IsEncodedInTheInput()
    {
        _list = [];

        var cut = RenderPage("?q=%22%3E%3Cscript%3Ealert(1)%3C%2Fscript%3E");

        cut.FindAll("script").ShouldBeEmpty();
        cut.Find("#users-q").GetAttribute("value").ShouldBe("\"><script>alert(1)</script>");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S1")]
    public void Markup_IsMobileFriendly_ListOfCardsNotATable_WithLabelledControls()
    {
        _list = [Anna("Moderator"), Pavel()];

        var cut = RenderPage();

        cut.FindAll("table").ShouldBeEmpty();
        cut.FindAll("ul.user-list > li.user-card").Count.ShouldBe(2);
        cut.FindAll("[data-user] dl dt").Select(d => d.TextContent).Distinct().ShouldBe(["Roles", "Sign-in methods", "Staff roles", "Registered"]);
        cut.FindAll(".badge").ShouldAllBe(b => b.TextContent.Length > 0);
        cut.Find("a[data-action=revoke-Moderator]").GetAttribute("aria-label").ShouldBe("Revoke Moderator (anna.k@gmail.com)");
    }

    [Fact]
    public void Page_NeverShowsATokenOrAnAuthText()
    {
        _list = [Anna()];

        var cut = RenderPage();

        cut.Markup.ShouldNotContain("Bearer");
        cut.Markup.ShouldNotContain("Exception");
    }

    [Fact]
    public async Task Change_WithoutAHttpContext_DoesNothing()
    {
        _list = [Anna()];
        Services.GetRequiredService<NavigationManager>().NavigateTo("/admin/users" + Confirm("grant", "Moderator", _anna));
        var cut = Render<UsersPage>();

        await PostAsync(cut, _anna.ToString("D"), "grant", "Moderator");

        VerifyNoChangeCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S2")]
    public void Post_WithoutConfirm_StillRendersTheNamedForm_SoTheSubmitCanBeDispatched()
    {
        _list = [Anna()];
        _http.Request.Method = "POST";

        var cut = RenderPage("?q=anna");

        cut.FindAll("form[method=post]").Count.ShouldBe(1);
        cut.FindAll("[data-confirm]").ShouldBeEmpty();
        // The list is read by the handler after the change, not before.
        _users.Verify(u => u.ListAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), Any), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S2")]
    public async Task Post_Submit_ChangesTheRole_ShowsTheMessage_AndDropsTheForm()
    {
        _list = [Anna()];
        GrantReturns(_anna, "Moderator", () => _list = [Anna("Moderator")]);
        _http.Request.Method = "POST";
        var cut = RenderPage("?q=anna");

        await PostAsync(cut, _anna.ToString("D"), "grant", "Moderator");

        _users.Verify(u => u.GrantAsync(_anna, "Moderator", Any), Times.Once);
        cut.Find("[data-role-result]").TextContent.ShouldStartWith("Moderator granted to anna.k@gmail.com.");
        cut.FindAll("form[method=post]").ShouldBeEmpty();
        cut.Find("[data-user-roles]").TextContent.ShouldContain("Moderator");
    }
}
