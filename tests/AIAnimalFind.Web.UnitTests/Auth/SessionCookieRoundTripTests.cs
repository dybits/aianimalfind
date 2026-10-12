using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>The session cookie through the real ASP.NET Core cookie handler with a real (ephemeral) Data Protection key ring.</summary>
public sealed class SessionCookieRoundTripTests : IDisposable
{
    private static readonly Guid _userId = Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");

    private readonly SessionCookieHost _host = SessionCookieHost.Create();

    public void Dispose() => _host.Dispose();

    private SessionTicket Ticket(string accessToken = "AT-secret-value", string email = "anna.k@example.com", params string[] roles)
    {
        var factory = _host.Services.GetRequiredService<SessionTicketFactory>();
        var tokens = new AuthTokenPair(accessToken, "RT-secret-value", 900, 14 * 24 * 3600);
        return factory.Create(tokens, new AuthMe(_userId, email, roles.Length == 0 ? ["User"] : roles), factory.AbsoluteEnd(tokens));
    }

    private async Task<DefaultHttpContext> SignedInResponseAsync(SessionTicket ticket)
    {
        var context = _host.NewContext();
        await SessionCookieHost.SignInAsync(context, ticket);
        return context;
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S2")]
    public async Task SignIn_SetCookie_HasThePrefixAndAllSecurityFlags()
    {
        var context = await SignedInResponseAsync(Ticket());

        var header = context.Response.Headers.SetCookie.ShouldHaveSingleItem()!.ToLowerInvariant();
        header.ShouldStartWith("__host-aaf.session=");
        header.ShouldContain("; httponly");
        header.ShouldContain("; secure");
        header.ShouldContain("; samesite=lax");
        header.ShouldContain("; path=/");
        header.ShouldNotContain("domain");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S2")]
    public async Task SignIn_SetCookie_ExpiresAtTheAbsoluteSessionEnd()
    {
        var ticket = Ticket();
        var context = await SignedInResponseAsync(ticket);

        var header = context.Response.Headers.SetCookie.ShouldHaveSingleItem()!;
        var expires = header.Split(';').Select(part => part.Trim()).Single(part => part.StartsWith("expires=", StringComparison.OrdinalIgnoreCase))["expires=".Length..];
        DateTimeOffset.Parse(expires, System.Globalization.CultureInfo.InvariantCulture).ShouldBe(ticket.Properties.ExpiresUtc!.Value.AddTicks(-(ticket.Properties.ExpiresUtc.Value.Ticks % TimeSpan.TicksPerSecond)));
        ticket.Properties.ExpiresUtc.ShouldBe(_host.Time.GetUtcNow().AddDays(14));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S1")]
    public async Task SignIn_SetCookieValue_ContainsNoTokenEmailOrRoleInClear()
    {
        var context = await SignedInResponseAsync(Ticket(roles: "Admin"));

        var all = string.Join(";", context.Response.Headers.SetCookie!);
        all.ShouldNotContain("AT-secret-value");
        all.ShouldNotContain("RT-secret-value");
        all.ShouldNotContain("anna.k");
        all.ShouldNotContain("Admin");
        all.ShouldNotContain(_userId.ToString());
        all.ShouldNotContain("eyJ");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S1")]
    public async Task Authenticate_WithTheIssuedCookie_RestoresPrincipalAndTokens()
    {
        var context = await SignedInResponseAsync(Ticket(roles: "Admin"));

        var next = _host.NewContext(cookies: SessionCookieHost.CookiePairs(context));
        var result = await next.AuthenticateAsync(SessionCookie.Scheme);

        result.Succeeded.ShouldBeTrue();
        result.Principal!.FindFirst("email")!.Value.ShouldBe("anna.k@example.com");
        result.Principal.IsInRole("Admin").ShouldBeTrue();
        result.Properties!.GetTokenValue("refresh_token").ShouldBe("RT-secret-value");
        result.Properties.GetTokenValue("access_token").ShouldBe("AT-secret-value");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S1")]
    public async Task Authenticate_TamperedCookie_IsAnonymous()
    {
        var context = await SignedInResponseAsync(Ticket());
        var pair = SessionCookieHost.CookiePairs(context).Single();
        var tampered = pair[..^3] + (pair.EndsWith("AAA", StringComparison.Ordinal) ? "BBB" : "AAA");

        var result = await _host.NewContext(cookies: [tampered]).AuthenticateAsync(SessionCookie.Scheme);

        result.Succeeded.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S2")]
    public async Task Authenticate_AfterTheAbsoluteEnd_IsAnonymous()
    {
        var context = await SignedInResponseAsync(Ticket());
        var cookies = SessionCookieHost.CookiePairs(context);

        _host.Time.Advance(TimeSpan.FromDays(13));
        (await _host.NewContext(cookies: cookies).AuthenticateAsync(SessionCookie.Scheme)).Succeeded.ShouldBeTrue();

        _host.Time.Advance(TimeSpan.FromDays(1) + TimeSpan.FromSeconds(1));
        (await _host.NewContext(cookies: cookies).AuthenticateAsync(SessionCookie.Scheme)).Succeeded.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S2")]
    public async Task SignIn_LargeTicket_IsChunkedAndEveryChunkKeepsThePrefixAndFlags()
    {
        var context = await SignedInResponseAsync(Ticket(accessToken: new string('x', 6000)));

        var headers = context.Response.Headers.SetCookie.Select(h => h!.ToLowerInvariant()).ToList();
        headers.Count.ShouldBeGreaterThan(1);
        headers.ShouldAllBe(h => h.StartsWith("__host-aaf.session", StringComparison.Ordinal));
        headers.ShouldAllBe(h => h.Contains("; secure", StringComparison.Ordinal) && h.Contains("; httponly", StringComparison.Ordinal) && h.Contains("; samesite=lax", StringComparison.Ordinal));
        headers.ShouldAllBe(h => !h.Contains("domain", StringComparison.Ordinal));

        var result = await _host.NewContext(cookies: SessionCookieHost.CookiePairs(context)).AuthenticateAsync(SessionCookie.Scheme);
        result.Succeeded.ShouldBeTrue();
        result.Properties!.GetTokenValue("access_token")!.Length.ShouldBe(6000);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S2")]
    public async Task SignOut_DeletesTheCookieWithTheSameScope()
    {
        var context = _host.NewContext();

        await context.SignOutAsync(SessionCookie.Scheme);

        var header = context.Response.Headers.SetCookie.ShouldHaveSingleItem()!.ToLowerInvariant();
        header.ShouldStartWith("__host-aaf.session=;");
        header.ShouldContain("path=/");
        header.ShouldContain("expires=thu, 01 jan 1970");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S9")]
    [Trait("AC", "FEAT-004/US-6/S2")]
    [InlineData("/account", null, "/login?returnUrl=%2Faccount")]
    [InlineData("/admin", null, "/login?returnUrl=%2Fadmin")]
    [InlineData("/account", "?tab=a", "/login?returnUrl=%2Faccount%3Ftab%3Da")]
    [InlineData("/login", null, "/login?returnUrl=%2Faccount")]
    [InlineData("/account/logout", null, "/login?returnUrl=%2Faccount")]
    public async Task Challenge_Anonymous_RedirectsToLoginWithAValidatedReturnUrl(string path, string? query, string expectedLocation)
    {
        var context = _host.NewContext(path, query);

        await context.ChallengeAsync(SessionCookie.Scheme);

        context.Response.StatusCode.ShouldBe(StatusCodes.Status302Found);
        context.Response.Headers.Location.ToString().ShouldBe(expectedLocation);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S3")]
    public async Task Challenge_AfterTheSessionEnded_AddsTheReasonMarker()
    {
        var context = _host.NewContext("/account");
        context.Items[SessionCookie.SessionEndedItemKey] = true;

        await context.ChallengeAsync(SessionCookie.Scheme);

        context.Response.Headers.Location.ToString().ShouldBe("/login?returnUrl=%2Faccount&reason=session-ended");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-6/S4")]
    public async Task Forbid_SignedInUser_RedirectsToAccessDeniedWithoutAReturnUrl()
    {
        var context = _host.NewContext("/admin");

        await context.ForbidAsync(SessionCookie.Scheme);

        context.Response.StatusCode.ShouldBe(StatusCodes.Status302Found);
        context.Response.Headers.Location.ToString().ShouldBe("/access-denied");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-6/S3")]
    [Trait("AC", "FEAT-004/US-6/S4")]
    [InlineData(new[] { "User" }, false)]
    [InlineData(new[] { "User", "Moderator" }, false)]
    [InlineData(new[] { "Admin" }, true)]
    [InlineData(new[] { "User", "Admin" }, true)]
    public async Task AdminPolicy_IsMetOnlyByTheAdminRole(string[] roles, bool allowed)
    {
        var principal = Ticket(roles: roles).Principal;
        var authorization = _host.Services.GetRequiredService<IAuthorizationService>();

        var result = await authorization.AuthorizeAsync(principal, SessionCookie.AdminPolicy);

        result.Succeeded.ShouldBe(allowed);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-6/S4")]
    public async Task AdminPolicy_Anonymous_IsNotMet()
    {
        var authorization = _host.Services.GetRequiredService<IAuthorizationService>();

        (await authorization.AuthorizeAsync(new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity()), SessionCookie.AdminPolicy))
            .Succeeded.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S3")]
    public void Antiforgery_Options_UseTheHostPrefixStrictSameSiteAndTheHeader()
    {
        var options = _host.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Antiforgery.AntiforgeryOptions>>().Value;

        options.Cookie.Name.ShouldBe("__Host-aaf.af");
        options.Cookie.SecurePolicy.ShouldBe(CookieSecurePolicy.Always);
        options.Cookie.SameSite.ShouldBe(SameSiteMode.Strict);
        options.Cookie.HttpOnly.ShouldBeTrue();
        options.HeaderName.ShouldBe("X-CSRF-TOKEN");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S2")]
    public void CookieOptions_AreNotSlidingAndCarryNoDomain()
    {
        var options = _host.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>().Get(SessionCookie.Scheme);

        options.SlidingExpiration.ShouldBeFalse();
        options.Cookie.Domain.ShouldBeNull();
        options.ReturnUrlParameter.ShouldBe("returnUrl");
        options.LoginPath.Value.ShouldBe("/login");
        options.AccessDeniedPath.Value.ShouldBe("/access-denied");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S2")]
    public void CookieSetup_OtherSchemes_AreLeftAlone()
    {
        var setup = new SessionCookieSetup(TimeProvider.System);
        var options = new Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions();
        var before = options.Cookie.Name;

        setup.Configure("Other", options);

        options.Cookie.Name.ShouldBe(before);
        Should.Throw<ArgumentNullException>(() => setup.Configure("x", null!));
    }
}
