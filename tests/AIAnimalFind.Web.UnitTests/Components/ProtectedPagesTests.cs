using System.Reflection;
using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using AdminIndex = AIAnimalFind.Web.Components.Pages.Admin.Index;

namespace AIAnimalFind.Web.UnitTests.Components;

public sealed class ProtectedPagesTests : WebTestContext
{
    [Fact]
    [Trait("AC", "FEAT-004/US-6/S1")]
    public void Account_ShowsTheWelcomeHeadingWithTheEmailInTheCardAndLinksInsteadOfTiles()
    {
        var cut = Render<Account>(p => p.AddCascadingValue(State(User("anna.k@example.com"))));

        cut.FindAll("h1").Count.ShouldBe(1);
        cut.Find("h1").TextContent.ShouldBe("Welcome");
        cut.Find(".ac-tag [data-account-email]").TextContent.ShouldBe("anna.k@example.com");
        cut.Markup.ShouldNotContain("coming soon");
        cut.FindAll("ul.link-tiles").ShouldBeEmpty();
        cut.FindAll(".ac-tag a").Select(a => a.GetAttribute("href")).ShouldBe(["/account/email-verification", "/my/listings", "/my/contact-requests", "/listings/new"]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-6/S1")]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public void Account_EmailWithMarkup_IsEncoded()
    {
        var cut = Render<Account>(p => p.AddCascadingValue(State(User("<img src=x onerror=alert(1)>@e.com"))));

        cut.FindAll("img").ShouldBeEmpty();
        cut.Find("[data-account-email]").TextContent.ShouldBe("<img src=x onerror=alert(1)>@e.com");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-6/S1")]
    public void Account_WithoutAuthenticationState_RendersAnEmptyWelcomeNotACrash()
    {
        var cut = Render<Account>();

        cut.Find("h1").TextContent.Trim().ShouldBe("Welcome");
        cut.Find("[data-account-email]").TextContent.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-6/S3")]
    [Trait("AC", "FEAT-009/US-1/S1")]
    public void Admin_ShowsTheAdministrationHeadingAndTheLinkToUsersAndRoles_NotTheComingSoonText()
    {
        var cut = Render<AdminIndex>();

        cut.FindAll("h1").Select(h => h.TextContent).ShouldBe(["Administration"]);
        cut.Find("a[href='/admin/users']").TextContent.ShouldBe("Users and roles");
        cut.Find("a[href='/admin/listings/reports']").TextContent.ShouldBe("Reported listings");
        cut.Markup.ShouldNotContain("coming soon");
        cut.Markup.ShouldNotContain("User and role management");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-6/S4")]
    public void AccessDenied_ShowsAccessDeniedAndNoAdminContent()
    {
        var cut = Render<AccessDenied>();

        cut.FindAll("h1").Select(h => h.TextContent).ShouldBe(["Access denied"]);
        cut.Markup.ShouldNotContain("Administration");
        cut.Markup.ShouldNotContain("role management");
        cut.Find("a").GetAttribute("href").ShouldBe("/");
    }
}

/// <summary>The authorization matrix of every routable component: what each page demands, and who passes.</summary>
public sealed class PageAuthorizationMatrixTests : IDisposable
{
    private static readonly string[] _user = ["User"];
    private static readonly string[] _userModerator = ["User", "Moderator"];
    private static readonly string[] _admin = ["Admin"];

    private readonly SessionCookieHost _host = SessionCookieHost.Create();

    public void Dispose() => _host.Dispose();

    private sealed record Expectation(bool AllowAnonymous, bool RequiresAuthorization, string? Policy);

    // The decision for every route, by design (02-architecture.md section 3.1). A new page must be added here on purpose.
    private static readonly Dictionary<string, Expectation> _expected = new(StringComparer.Ordinal)
    {
        ["/"] = new(AllowAnonymous: true, RequiresAuthorization: false, Policy: null),
        ["/login"] = new(true, false, null),
        ["/register"] = new(true, false, null),
        ["/access-denied"] = new(true, false, null),
        ["/error"] = new(true, false, null),
        ["/not-found"] = new(true, false, null),
        ["/account"] = new(false, true, null),
        ["/admin"] = new(false, true, "Admin"),

        // FEAT-005 PR 1 (02-architecture.md section 3.2): publishing and viewing listings.
        ["/listings"] = new(true, false, null),
        ["/listings/new"] = new(false, true, null),
        ["/listings/{id:guid}"] = new(true, false, null),
        ["/my/listings"] = new(false, true, null),

        // FEAT-005 PR 2: manage the own listing.
        ["/listings/{id:guid}/edit"] = new(false, true, null),
        ["/listings/{id:guid}/close"] = new(false, true, null),
        ["/listings/{id:guid}/delete"] = new(false, true, null),

        // FEAT-017: the redirect page after a chip match.
        ["/listings/{id:guid}/possible-match"] = new(false, true, null),

        // FEAT-005 PR 4: reports and moderation (the Moderator policy is the UI check of the ticket role: Moderator or Admin).
        ["/listings/{id:guid}/report"] = new(false, true, null),
        ["/admin/listings/reports"] = new(false, true, "Moderator"),
        ["/admin/listings/{id:guid}"] = new(false, true, "Moderator"),
        ["/admin/match-feedback"] = new(false, true, "Moderator"),

        // FEAT-009: role management (Admin only).
        ["/admin/users"] = new(false, true, "Admin"),

        // FEAT-010: delete my account (signed in; the proof is checked by Auth).
        ["/account/delete"] = new(false, true, null),

        // FEAT-010: the public confirmation (nobody is signed in any more, and it shows no personal data).
        ["/account/deleted"] = new(true, false, null),

        // FEAT-011: contact requests (signed in; Main decides who may do what and answers "Not found" to everyone else).
        ["/listings/{id:guid}/contact"] = new(false, true, null),
        ["/my/contact-requests"] = new(false, true, null),
        ["/my/contact-requests/{id:guid}"] = new(false, true, null),

        // FEAT-013: e-mail verification. The status page needs a session; the page the e-mail link opens is public on purpose (any device, signed in or not).
        ["/account/email-verification"] = new(false, true, null),

        // FEAT-025: the stop link of the AI-match e-mails needs a session (the person signs in and comes back); opening it changes nothing.
        ["/account/match-emails/stop"] = new(false, true, null),
        ["/verify-email"] = new(true, false, null),

        // FEAT-015: the privacy page is information for everyone (no sign-in, no personal data).
        ["/privacy"] = new(true, false, null),
    };

    private static List<(string Route, Type Component)> Routes() =>
        typeof(Program).Assembly.GetTypes()
            .SelectMany(type => type.GetCustomAttributes<RouteAttribute>().Select(route => (route.Template, type)))
            .ToList();

    private static ClaimsPrincipal Principal(params string[] roles) =>
        SessionTicketFactory.CreatePrincipal(new AuthMe(Guid.NewGuid(), "anna.k@example.com", roles), "sid-matrix-0123456789");

    [Fact]
    [Trait("AC", "FEAT-004/US-6/S4")]
    public void Routes_AreExactlyTheDecidedOnes()
    {
        Routes().Select(r => r.Route).Order(StringComparer.Ordinal).ShouldBe(_expected.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-6/S4")]
    [Trait("AC", "FEAT-004/US-6/S2")]
    public void EveryRoutableComponent_HasTheDecidedAuthorizationAttributes()
    {
        foreach (var (route, component) in Routes())
        {
            var expected = _expected[route];
            var authorize = component.GetCustomAttributes<AuthorizeAttribute>().ToList();
            var anonymous = component.GetCustomAttributes<AllowAnonymousAttribute>().Any();

            anonymous.ShouldBe(expected.AllowAnonymous, $"{route}: AllowAnonymous");
            (authorize.Count > 0).ShouldBe(expected.RequiresAuthorization, $"{route}: Authorize");
            authorize.SingleOrDefault()?.Policy.ShouldBe(expected.Policy, $"{route}: policy");
            (anonymous && authorize.Count > 0).ShouldBeFalse($"{route}: never both");
        }
    }

    public static TheoryData<string, bool, bool, bool, bool> Matrix => new()
    {
        // route, anonymous, User, User+Moderator, Admin
        { "/", true, true, true, true },
        { "/login", true, true, true, true },
        { "/register", true, true, true, true },
        { "/access-denied", true, true, true, true },
        { "/error", true, true, true, true },
        { "/not-found", true, true, true, true },
        { "/account", false, true, true, true },
        { "/admin", false, false, false, true },
        { "/listings", true, true, true, true },
        { "/listings/new", false, true, true, true },
        { "/listings/{id:guid}", true, true, true, true },
        { "/my/listings", false, true, true, true },
        { "/listings/{id:guid}/edit", false, true, true, true },
        { "/listings/{id:guid}/close", false, true, true, true },
        { "/listings/{id:guid}/delete", false, true, true, true },
        { "/listings/{id:guid}/possible-match", false, true, true, true },
        { "/listings/{id:guid}/report", false, true, true, true },
        { "/admin/listings/reports", false, false, true, true },
        { "/admin/listings/{id:guid}", false, false, true, true },
        { "/admin/match-feedback", false, false, true, true },
        { "/admin/users", false, false, false, true },
        { "/account/delete", false, true, true, true },
        { "/account/deleted", true, true, true, true },
        { "/listings/{id:guid}/contact", false, true, true, true },
        { "/my/contact-requests", false, true, true, true },
        { "/my/contact-requests/{id:guid}", false, true, true, true },
        { "/account/email-verification", false, true, true, true },
        { "/account/match-emails/stop", false, true, true, true },
        { "/verify-email", true, true, true, true },
        { "/privacy", true, true, true, true },
    };

    [Theory]
    [Trait("AC", "FEAT-004/US-6/S2")]
    [Trait("AC", "FEAT-004/US-6/S3")]
    [Trait("AC", "FEAT-004/US-6/S4")]
    [MemberData(nameof(Matrix))]
    public async Task EveryRoute_IsOpenedByExactlyTheDecidedPrincipals(string route, bool anonymous, bool user, bool userModerator, bool admin)
    {
        var component = Routes().Single(r => r.Route == route).Component;
        var authorizeData = component.GetCustomAttributes<AuthorizeAttribute>().Cast<IAuthorizeData>().ToList();
        var policy = await AuthorizationPolicy.CombineAsync(_host.Services.GetRequiredService<IAuthorizationPolicyProvider>(), authorizeData);
        var authorization = _host.Services.GetRequiredService<IAuthorizationService>();

        async Task<bool> OpensAsync(ClaimsPrincipal principal) =>
            component.GetCustomAttributes<AllowAnonymousAttribute>().Any() || (policy is not null && (await authorization.AuthorizeAsync(principal, policy)).Succeeded);

        (await OpensAsync(Anonymous())).ShouldBe(anonymous, $"{route}: anonymous");
        (await OpensAsync(Principal(_user))).ShouldBe(user, $"{route}: User");
        (await OpensAsync(Principal(_userModerator))).ShouldBe(userModerator, $"{route}: User+Moderator");
        (await OpensAsync(Principal(_admin))).ShouldBe(admin, $"{route}: Admin");
    }

    private static ClaimsPrincipal Anonymous() => new(new ClaimsIdentity());
}
