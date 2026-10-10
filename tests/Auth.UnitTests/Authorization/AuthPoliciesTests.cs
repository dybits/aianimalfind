using System.Security.Claims;
using Auth.Api.Hosting;
using Auth.Api.Hosting.Authorization;
using Auth.Infrastructure.Identity;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.UnitTests.Authorization;

public sealed class AuthPoliciesTests
{
    private static async Task<bool> SucceedsAsync(string policy, ClaimsPrincipal principal, FakeCurrentRoleReader? database = null)
    {
        await using var provider = TestAuthorization.Provider(database ?? TestPrincipals.DatabaseMatchingTheTokens());

        var result = await provider.GetRequiredService<IAuthorizationService>().AuthorizeAsync(principal, null, policy);

        return result.Succeeded;
    }

    [Theory]
    [InlineData("anonymous", false)]
    [InlineData("user", true)]
    [InlineData("other user", true)]
    [InlineData("moderator", true)]
    [InlineData("admin", true)]
    [Trait("AC", "US-8/S6")]
    public async Task Authenticated_Caller_OnlyAnonymousIsDenied(string caller, bool expected)
    {
        var principal = TestPrincipals.All().Single(c => c.Name == caller).Principal;

        (await SucceedsAsync(AuthPolicies.Authenticated, principal)).ShouldBe(expected);
    }

    [Theory]
    [InlineData("anonymous", false)]
    [InlineData("user", false)]
    [InlineData("other user", false)]
    [InlineData("moderator", true)]
    [InlineData("admin", true)]
    [Trait("AC", "FEAT-003/US-9/S1")]
    [Trait("AC", "FEAT-003/US-9/S4")]
    public async Task Moderator_Caller_AModeratorAndAnAdminPass_AUserAndAnonymousDoNot(string caller, bool expected)
    {
        var principal = TestPrincipals.All().Single(c => c.Name == caller).Principal;

        (await SucceedsAsync(AuthPolicies.Moderator, principal)).ShouldBe(expected);
    }

    [Theory]
    [InlineData("anonymous", false)]
    [InlineData("user", false)]
    [InlineData("other user", false)]
    [InlineData("moderator", false)]
    [InlineData("admin", true)]
    [Trait("AC", "FEAT-003/US-9/S2")]
    [Trait("AC", "FEAT-003/US-9/S4")]
    public async Task Admin_Caller_OnlyAnAdminPasses_AModeratorDoesNot(string caller, bool expected)
    {
        var principal = TestPrincipals.All().Single(c => c.Name == caller).Principal;

        (await SucceedsAsync(AuthPolicies.Admin, principal)).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-9/S1")]
    public async Task Moderator_AnAdminWithoutTheExplicitModeratorRole_Passes()
    {
        // The database holds Admin only (no explicit Moderator): the hierarchy, not a second role, lets the Admin through.
        var database = new FakeCurrentRoleReader().Set(TestPrincipals.AdminId, RoleNames.User, RoleNames.Admin);

        (await SucceedsAsync(AuthPolicies.Moderator, TestPrincipals.Admin(), database)).ShouldBeTrue();
        database.Reads.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S11")]
    [Trait("AC", "FEAT-003/US-12/S4")]
    public async Task Admin_TokenSaysAdminButTheDatabaseSaysUser_IsDenied()
    {
        // The Admin was revoked a minute ago and still holds an unexpired access token with the claim "Admin".
        var database = new FakeCurrentRoleReader().Set(TestPrincipals.AdminId, RoleNames.User);

        (await SucceedsAsync(AuthPolicies.Admin, TestPrincipals.Admin(), database)).ShouldBeFalse();
        (await SucceedsAsync(AuthPolicies.Moderator, TestPrincipals.Admin(), database)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S11")]
    public async Task Admin_TokenSaysUserButTheDatabaseSaysAdmin_IsAllowedBecauseTheDatabaseDecides()
    {
        var database = new FakeCurrentRoleReader().Set(TestPrincipals.AnnaId, RoleNames.User, RoleNames.Admin);

        (await SucceedsAsync(AuthPolicies.Admin, TestPrincipals.User(), database)).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S11")]
    public async Task Admin_AccountThatNoLongerExists_IsDenied()
    {
        (await SucceedsAsync(AuthPolicies.Admin, TestPrincipals.Admin(), new FakeCurrentRoleReader())).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-9/S4")]
    public async Task Admin_AuthenticatedCallerWithoutASubject_IsDeniedWithoutReadingTheDatabase()
    {
        var database = TestPrincipals.DatabaseMatchingTheTokens();

        (await SucceedsAsync(AuthPolicies.Admin, TestPrincipals.WithoutSubject(), database)).ShouldBeFalse();
        database.Reads.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-9/S4")]
    public async Task Admin_SubjectThatIsNotAGuid_IsDenied()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "not-a-guid"), new Claim("role", "Admin")], "Bearer", "sub", "role"));

        (await SucceedsAsync(AuthPolicies.Admin, principal)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-9/S4")]
    public async Task Policies_RoleClaimOfAnAnonymousIdentity_IsNeverEnough()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", TestPrincipals.AdminId.ToString("D")), new Claim("role", "Admin")]));

        (await SucceedsAsync(AuthPolicies.Admin, principal)).ShouldBeFalse();
        (await SucceedsAsync(AuthPolicies.Moderator, principal)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-9/S1")]
    public void Policies_RoleChecks_UseTheCurrentRoleRequirementAndNeverAPlainRoleRequirement()
    {
        var options = new AuthorizationOptions();

        AuthPolicies.Configure(options);

        foreach (var name in new[] { AuthPolicies.Moderator, AuthPolicies.Admin })
        {
            var policy = options.GetPolicy(name).ShouldNotBeNull();
            policy.Requirements.ShouldContain(requirement => requirement is CurrentRoleRequirement);
            policy.Requirements.ShouldNotContain(requirement => requirement is RolesAuthorizationRequirement);
            policy.Requirements.ShouldContain(requirement => requirement is DenyAnonymousAuthorizationRequirement);
            policy.AuthenticationSchemes.ShouldBe(["Bearer"]);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-9/S1")]
    public void Requirement_Hierarchy_AdminIsEnoughForAModeratorCheckButNotTheOtherWayRound()
    {
        var moderator = CurrentRoleRequirement.Moderator;
        var admin = CurrentRoleRequirement.Admin;

        moderator.Accepts(RoleNames.Admin).ShouldBeTrue();
        moderator.Accepts(RoleNames.Moderator).ShouldBeTrue();
        moderator.Accepts(RoleNames.User).ShouldBeFalse();
        admin.Accepts(RoleNames.Admin).ShouldBeTrue();
        admin.Accepts(RoleNames.Moderator).ShouldBeFalse();
        admin.Accepts("admin").ShouldBeFalse("role names are compared ordinally");
    }

    [Fact]
    [Trait("AC", "US-8/S6")]
    public void Authenticated_Policy_UsesTheJwtBearerScheme()
    {
        var options = new AuthorizationOptions();

        AuthPolicies.Configure(options);

        options.GetPolicy(AuthPolicies.Authenticated).ShouldNotBeNull().AuthenticationSchemes.ShouldBe(["Bearer"]);
    }
}
