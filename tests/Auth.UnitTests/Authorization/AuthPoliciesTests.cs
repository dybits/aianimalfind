using System.Security.Claims;
using Auth.Api.Hosting;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.UnitTests.Authorization;

public sealed class AuthPoliciesTests
{
    private static async Task<bool> SucceedsAsync(string policy, ClaimsPrincipal principal)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(AuthPolicies.Configure);
        await using var provider = services.BuildServiceProvider();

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
    [InlineData("admin", false)]
    [Trait("AC", "US-9/S3")]
    public async Task Moderator_Caller_OnlyAModeratorPasses(string caller, bool expected)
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
    [Trait("AC", "US-9/S3")]
    public async Task Admin_Caller_OnlyAnAdminPasses(string caller, bool expected)
    {
        var principal = TestPrincipals.All().Single(c => c.Name == caller).Principal;

        (await SucceedsAsync(AuthPolicies.Admin, principal)).ShouldBe(expected);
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
