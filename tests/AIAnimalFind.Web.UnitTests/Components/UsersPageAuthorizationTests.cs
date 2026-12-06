using System.Reflection;
using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Auth.Users;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using UsersPage = AIAnimalFind.Web.Components.Pages.Admin.Users;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>
/// Who may open <c>/admin/users</c> and post a role change: the Admin policy of the ticket (convenience, BR-1), then the 403 of Auth for
/// a stale cookie. The page adds no privilege of its own: it forwards the caller's own token.
/// </summary>
public sealed class UsersPageAuthorizationTests : WebTestContext
{
    private static readonly Guid _anna = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");

    private readonly Mock<IAuthUsersClient> _users = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public UsersPageAuthorizationTests()
    {
        Services.AddSingleton(_users.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.User = User("admin@example.com", "Admin");
        _http.Request.ContentType = "application/x-www-form-urlencoded";
        _http.Request.Form = new FormCollection([]);
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    private static ClaimsPrincipal Principal(params string[] roles) =>
        SessionTicketFactory.CreatePrincipal(new AuthMe(Guid.NewGuid(), "anna.k@example.com", roles), "sid-users-0123456789");

    private static UsersResult<UserPageWire> OneUser() =>
        UsersResult<UserPageWire>.Success(new UserPageWire([new UserSummaryWire(_anna, "anna.k@gmail.com", ["User"], "Eligible", ["Google"], DateTimeOffset.UnixEpoch)], 1, 20, 1));

    private void ListReturns(UsersResult<UserPageWire> result) =>
        _users.Setup(u => u.ListAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), Any)).ReturnsAsync(result);

    private static async Task<bool> PolicyAllowsAsync(ClaimsPrincipal principal)
    {
        using var host = SessionCookieHost.Create();
        var attributes = typeof(UsersPage).GetCustomAttributes<AuthorizeAttribute>().Cast<IAuthorizeData>().ToList();
        var policy = await AuthorizationPolicy.CombineAsync(host.Services.GetRequiredService<IAuthorizationPolicyProvider>(), attributes);
        return policy is not null && (await host.Services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(principal, policy)).Succeeded;
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S12")]
    public void Page_RequiresTheAdminPolicy_AndIsNotAnonymous()
    {
        var authorize = typeof(UsersPage).GetCustomAttributes<AuthorizeAttribute>().ShouldHaveSingleItem();

        authorize.Policy.ShouldBe(SessionCookie.AdminPolicy);
        typeof(UsersPage).GetCustomAttributes<AllowAnonymousAttribute>().ShouldBeEmpty();
        typeof(UsersPage).GetCustomAttributes<RouteAttribute>().Select(r => r.Template).ShouldBe(["/admin/users"]);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S12")]
    public async Task Policy_Admin_Passes()
    {
        (await PolicyAllowsAsync(Principal("Admin"))).ShouldBeTrue();
        (await PolicyAllowsAsync(Principal("User", "Admin"))).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S12")]
    [Trait("AC", "FEAT-009/US-2/S3")]
    public async Task Policy_Visitor_User_AndModerator_AreRefused_SoNoClientCallIsMade()
    {
        (await PolicyAllowsAsync(new ClaimsPrincipal(new ClaimsIdentity()))).ShouldBeFalse();
        (await PolicyAllowsAsync(Principal("User"))).ShouldBeFalse();
        (await PolicyAllowsAsync(Principal("User", "Moderator"))).ShouldBeFalse();
        (await PolicyAllowsAsync(Principal("Moderator"))).ShouldBeFalse();

        // The endpoint pipeline stops before the component is created, so nothing reaches the client.
        _users.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S12")]
    public void StaleAdminCookie_AuthAnswers403_ThePersonGoesToAccessDenied_WithoutSeeingAnyUser()
    {
        ListReturns(UsersResult<UserPageWire>.Failed(new UsersFailure(403, null, null, null, null)));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/admin/users?q=anna");

        var cut = Render<UsersPage>(p => p.AddCascadingValue(_http));

        Uri.ShouldEndWith("/access-denied");
        cut.FindAll("[data-user]").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("anna.k@gmail.com");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S12")]
    public async Task StaleAdminCookie_OnAPostedChange_Auth403_GoesToAccessDenied_AndNothingIsShownAsDone()
    {
        ListReturns(OneUser());
        _users.Setup(u => u.GrantAsync(_anna, "Admin", Any)).ReturnsAsync(UsersResult<UserRolesWire>.Failed(new UsersFailure(403, null, null, null, null)));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/admin/users?confirm=grant%3AAdmin%3A{_anna:D}");
        var cut = Render<UsersPage>(p => p.AddCascadingValue(_http));
        var model = typeof(UsersPage).GetProperty("ChangeInput", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<RoleChangeInput>();
        model.UserId = _anna.ToString("D");
        model.Action = "grant";
        model.Role = "Admin";

        await cut.Find("form[method=post]").SubmitAsync();

        Uri.ShouldEndWith("/access-denied");
        cut.FindAll("[data-role-result]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S12")]
    public void ConfirmForm_IsANamedEditFormPost_ProtectedByTheAntiforgeryMiddleware()
    {
        // The token itself is added by the Blazor endpoint renderer for a named post form (not visible in a component test); here the
        // wiring is pinned: the form is a named EditForm posting, nothing switches the check off, and the pipeline runs UseAntiforgery.
        ListReturns(OneUser());
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/admin/users?confirm=grant%3AModerator%3A{_anna:D}");

        var cut = Render<UsersPage>(p => p.AddCascadingValue(_http));

        cut.Find("form[method=post]").ShouldNotBeNull();
        var razor = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Pages", "Admin", "Users.razor"));
        razor.ShouldContain("FormName=\"role-change\"");
        razor.ShouldContain("method=\"post\"");
        razor.ShouldNotContain("DisableAntiforgery", Case.Insensitive);
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "Hosting", "WebHostingExtensions.cs")).ShouldContain("app.UseAntiforgery();");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S12")]
    public void PageWithoutAConfirm_HasNoPostForm_SoNothingCanBeChangedByAGet()
    {
        ListReturns(OneUser());
        Services.GetRequiredService<NavigationManager>().NavigateTo("/admin/users");

        var cut = Render<UsersPage>(p => p.AddCascadingValue(_http));

        cut.FindAll("form[method=post]").ShouldBeEmpty();
        _users.Verify(u => u.GrantAsync(It.IsAny<Guid>(), It.IsAny<string>(), Any), Times.Never);
        _users.Verify(u => u.RevokeAsync(It.IsAny<Guid>(), It.IsAny<string>(), Any), Times.Never);
    }
}
