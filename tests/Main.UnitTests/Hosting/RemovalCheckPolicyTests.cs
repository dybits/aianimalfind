using System.Security.Claims;
using Main.Api.Hosting;
using Main.Infrastructure.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Main.UnitTests.Hosting;

/// <summary>
/// The scopes of the two internal routes (FEAT-040, ADR-0043), over the real <see cref="InternalCallerHandler"/>: the removal-check scope
/// cannot erase, and the erase scope cannot ask. The user-bound rules of the token are the ones of <see cref="InternalAuthenticationTests"/>.
/// </summary>
public sealed class RemovalCheckPolicyTests
{
    private static readonly Guid _routeUser = Guid.Parse("22222222-3333-4444-5555-666666666666");

    private static ClaimsPrincipal Principal(params (string Type, string Value)[] claims) =>
        Raw([.. claims, ("erase_user", _routeUser.ToString("D")), ("jti", "token-1")]);

    private static ClaimsPrincipal Raw(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(claim => new Claim(claim.Type, claim.Value)), "Internal", "sub", "role"));

    private static async Task<bool> AuthorizeAsync(ClaimsPrincipal principal, string policy, string? routeUser = "22222222-3333-4444-5555-666666666666")
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(MainPolicies.Configure);
        services.AddSingleton<IAuthorizationHandler, InternalCallerHandler>();
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new MainJwtOptions { InternalCaller = "service:auth" }));
        await using var provider = services.BuildServiceProvider();

        var context = new DefaultHttpContext();
        if (routeUser is not null)
        {
            context.Request.RouteValues["userId"] = routeUser;
        }

        return (await provider.GetRequiredService<IAuthorizationService>().AuthorizeAsync(principal, context, policy)).Succeeded;
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void TheScopeNames_AreExactlyTheOnesOfThePlan()
    {
        InternalAuthentication.RemovalCheckScope.ShouldBe("users.removal-check");
        InternalAuthentication.ErasureScope.ShouldBe("users.erase");
        MainPolicies.InternalRemovalCheck.ShouldBe("InternalRemovalCheck");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public async Task TheRemovalCheckScope_PassesTheCheckPolicy_AndFailsTheErasurePolicy()
    {
        var principal = Principal(("sub", "service:auth"), ("scope", "users.removal-check"));

        (await AuthorizeAsync(principal, MainPolicies.InternalRemovalCheck)).ShouldBeTrue();
        (await AuthorizeAsync(principal, MainPolicies.InternalErasure)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public async Task TheEraseScope_PassesTheErasurePolicy_AndFailsTheCheckPolicy()
    {
        var principal = Principal(("sub", "service:auth"), ("scope", "users.erase"));

        (await AuthorizeAsync(principal, MainPolicies.InternalErasure)).ShouldBeTrue();
        (await AuthorizeAsync(principal, MainPolicies.InternalRemovalCheck)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public async Task BothScopesInOneToken_PassBothPolicies_TheIssuersNeverMakeSuchAToken()
    {
        var principal = Principal(("sub", "service:auth"), ("scope", "users.removal-check users.erase"));

        (await AuthorizeAsync(principal, MainPolicies.InternalRemovalCheck)).ShouldBeTrue();
        (await AuthorizeAsync(principal, MainPolicies.InternalErasure)).ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S10")]
    [InlineData("users.removal-check.x")]
    [InlineData("users.removal")]
    [InlineData("USERS.ERASE")]
    [InlineData("USERS.REMOVAL-CHECK")]
    [InlineData("users.erase-x")]
    [InlineData("xusers.removal-check")]
    [InlineData("")]
    public async Task LookAlikeScopes_FailBothPolicies(string scope)
    {
        var principal = Principal(("sub", "service:auth"), ("scope", scope));

        (await AuthorizeAsync(principal, MainPolicies.InternalRemovalCheck)).ShouldBeFalse();
        (await AuthorizeAsync(principal, MainPolicies.InternalErasure)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public async Task ATokenWithoutAScope_FailsTheCheckPolicy()
    {
        (await AuthorizeAsync(Principal(("sub", "service:auth")), MainPolicies.InternalRemovalCheck)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public async Task AnotherSubject_FailsTheCheckPolicy_EvenWithTheScope()
    {
        (await AuthorizeAsync(Principal(("sub", "service:other"), ("scope", "users.removal-check")), MainPolicies.InternalRemovalCheck)).ShouldBeFalse();
        (await AuthorizeAsync(Principal(("sub", "service:auth"), ("sub", "service:other"), ("scope", "users.removal-check")), MainPolicies.InternalRemovalCheck)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public async Task MissingJti_FailsTheCheckPolicy()
    {
        var principal = Raw(("sub", "service:auth"), ("scope", "users.removal-check"), ("erase_user", _routeUser.ToString("D")));

        (await AuthorizeAsync(principal, MainPolicies.InternalRemovalCheck)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public async Task ATokenBoundToAnotherUser_OrToNobody_FailsTheCheckPolicy()
    {
        var scope = ("scope", "users.removal-check");

        (await AuthorizeAsync(Raw(("sub", "service:auth"), scope, ("jti", "t"), ("erase_user", Guid.NewGuid().ToString("D"))), MainPolicies.InternalRemovalCheck)).ShouldBeFalse();
        (await AuthorizeAsync(Raw(("sub", "service:auth"), scope, ("jti", "t")), MainPolicies.InternalRemovalCheck)).ShouldBeFalse();
        (await AuthorizeAsync(Principal(("sub", "service:auth"), scope), MainPolicies.InternalRemovalCheck, routeUser: null)).ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S10")]
    [InlineData("User")]
    [InlineData("Moderator")]
    [InlineData("Admin")]
    public async Task AUserTokenOfAnyRole_FailsTheCheckPolicy(string role)
    {
        var principal = Principal(("sub", "11111111-2222-3333-4444-555555555555"), ("role", role), ("scope", "users.removal-check"));

        (await AuthorizeAsync(principal, MainPolicies.InternalRemovalCheck)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public async Task Anonymous_FailsTheCheckPolicy()
    {
        (await AuthorizeAsync(new ClaimsPrincipal(new ClaimsIdentity()), MainPolicies.InternalRemovalCheck)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void TheCheckPolicy_UsesTheInternalSchemeOnly()
    {
        var options = new AuthorizationOptions();
        MainPolicies.Configure(options);

        var policy = options.GetPolicy(MainPolicies.InternalRemovalCheck)!;

        policy.AuthenticationSchemes.ShouldBe([InternalAuthentication.Scheme]);
        policy.Requirements.OfType<InternalCallerRequirement>().Single().Scope.ShouldBe("users.removal-check");
    }
}
