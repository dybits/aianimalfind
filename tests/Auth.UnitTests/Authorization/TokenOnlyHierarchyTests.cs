using System.Security.Claims;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Auth.UnitTests.Authorization;

/// <summary>
/// "Services can apply the rule without calling Auth" (US-9 scenario 3): another service validates the access token offline and applies
/// Admin implies Moderator from the token alone, with the plain role policy <c>RequireRole("Moderator", "Admin")</c> and no database.
/// Tokens carry exactly the stored roles: an Admin token does not contain a Moderator claim.
/// </summary>
public sealed class TokenOnlyHierarchyTests : IDisposable
{
    private readonly ConfigurationSigningKeyProvider _keys = TestSigningKeys.Provider();
    private readonly JwtOptions _options = TestSigningKeys.Options();

    public void Dispose() => _keys.Dispose();

    private async Task<ClaimsPrincipal> ValidatedPrincipalAsync(params string[] roles)
    {
        var issuer = new AccessTokenIssuer(Options.Create(_options), _keys, TimeProvider.System);
        var user = new AppUser { Id = Guid.NewGuid(), Email = "someone@gmail.com" };
        var token = issuer.Issue(user, roles).Value;

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, JwtValidationParametersFactory.Create(_options, _keys));
        result.IsValid.ShouldBeTrue();
        return new ClaimsPrincipal(result.ClaimsIdentity);
    }

    private static async Task<bool> MainModeratorPolicyAsync(ClaimsPrincipal principal)
    {
        // What a consuming service writes: a plain role requirement, evaluated from the token only.
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(options => options.AddPolicy("Moderator", policy => policy.RequireAuthenticatedUser().RequireRole(RoleNames.Moderator, RoleNames.Admin)));
        await using var provider = services.BuildServiceProvider();

        return (await provider.GetRequiredService<IAuthorizationService>().AuthorizeAsync(principal, null, "Moderator")).Succeeded;
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-9/S3")]
    public async Task AnAdminToken_WithoutAModeratorClaim_PassesTheConsumersModeratorPolicy()
    {
        var principal = await ValidatedPrincipalAsync(RoleNames.User, RoleNames.Admin);

        principal.IsInRole(RoleNames.Moderator).ShouldBeFalse("the token carries exactly the stored roles");
        (await MainModeratorPolicyAsync(principal)).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-9/S3")]
    public async Task AModeratorToken_PassesTheConsumersModeratorPolicy_AUserTokenDoesNot()
    {
        (await MainModeratorPolicyAsync(await ValidatedPrincipalAsync(RoleNames.User, RoleNames.Moderator))).ShouldBeTrue();
        (await MainModeratorPolicyAsync(await ValidatedPrincipalAsync(RoleNames.User))).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-9/S3")]
    public async Task RevokingAdmin_LeavesNoImpliedModeratorInTheNextToken()
    {
        var afterRevoke = await ValidatedPrincipalAsync(RoleNames.User);

        afterRevoke.IsInRole(RoleNames.Admin).ShouldBeFalse();
        afterRevoke.IsInRole(RoleNames.Moderator).ShouldBeFalse();
        (await MainModeratorPolicyAsync(afterRevoke)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-9/S3")]
    public async Task AnAdminTokenWithAnExplicitModeratorGrant_ListsBothRolesAsStored()
    {
        var principal = await ValidatedPrincipalAsync(RoleNames.User, RoleNames.Moderator, RoleNames.Admin);

        principal.Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value).ShouldBe(["User", "Moderator", "Admin"], ignoreOrder: true);
    }
}
