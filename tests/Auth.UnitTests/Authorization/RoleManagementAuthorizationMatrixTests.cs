using System.Security.Claims;
using System.Security.Cryptography;
using Auth.Api.Features;
using Auth.Api.Hosting;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.Hosting;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Auth.UnitTests.Authorization;

/// <summary>
/// The authorization matrix of the three role management endpoints for an anonymous caller, a User, another User, a Moderator, an Admin
/// and a demoted Admin who still holds a token that says Admin. The real endpoint metadata, the real policies, the real current-role
/// handler and the real policy evaluator decide; only the database is a fake. 401 is a challenge, 403 is a forbid.
/// </summary>
public sealed class RoleManagementAuthorizationMatrixTests : IAsyncLifetime
{
    private static readonly Guid _existingTarget = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    private static readonly Guid _missingTarget = Guid.Parse("eeeeeeee-0000-0000-0000-000000000009");

    private static readonly string[] _routes =
    [
        "/api/auth/users",
        "/api/auth/users/{userId:guid}/roles",
        "/api/auth/users/{userId:guid}/roles/{role}",
    ];

    private WebApplication _app = null!;
    private List<RouteEndpoint> _endpoints = [];

    public ValueTask InitializeAsync()
    {
        _app = TestApp.Create(Environments.Development, services => services.AddAuthOpenApi());
        _app.MapAuthEndpoints();
        _endpoints = TestApp.Endpoints(_app);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    private static FakeCurrentRoleReader Database() => TestPrincipals.DatabaseMatchingTheTokens();

    private async Task<(PolicyAuthorizationResult Result, FakeCurrentRoleReader Database)> EvaluateAsync(
        string route,
        ClaimsPrincipal caller,
        FakeCurrentRoleReader? database = null,
        Guid? targetId = null)
    {
        database ??= Database();
        await using var provider = TestAuthorization.Provider(database);
        var endpoint = _endpoints.Single(candidate => candidate.RoutePattern.RawText == route);

        var httpContext = new DefaultHttpContext { RequestServices = provider, User = caller };
        if (targetId is { } id)
        {
            httpContext.Request.RouteValues["userId"] = id.ToString("D");
        }

        httpContext.SetEndpoint(endpoint);

        var policy = (await AuthorizationPolicy.CombineAsync(
            provider.GetRequiredService<IAuthorizationPolicyProvider>(),
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()))!;
        var authenticated = caller.Identity?.IsAuthenticated == true
            ? AuthenticateResult.Success(new AuthenticationTicket(caller, "Bearer"))
            : AuthenticateResult.NoResult();

        var result = await provider.GetRequiredService<IPolicyEvaluator>().AuthorizeAsync(policy, authenticated, httpContext, resource: httpContext);
        return (result, database);
    }

    public static TheoryData<string, string, string> Matrix()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var route in _routes)
        {
            data.Add(route, "anonymous", "401");
            data.Add(route, "user", "403");
            data.Add(route, "other user", "403");
            data.Add(route, "moderator", "403");
            data.Add(route, "admin", "allowed");
        }

        return data;
    }

    private static string Describe(PolicyAuthorizationResult result) =>
        result.Succeeded ? "allowed" : result.Challenged ? "401" : result.Forbidden ? "403" : "?";

    [Theory]
    [MemberData(nameof(Matrix))]
    [Trait("AC", "FEAT-003/US-5/S7")]
    [Trait("AC", "FEAT-003/US-5/S8")]
    [Trait("AC", "FEAT-003/US-5/S9")]
    [Trait("AC", "FEAT-003/US-6/S9")]
    [Trait("AC", "FEAT-003/US-10/S5")]
    public async Task Endpoint_Caller_IsAllowedOnlyAsAnAdminAndAnonymousIsChallengedNotForbidden(string route, string caller, string expected)
    {
        var principal = TestPrincipals.All().Single(candidate => candidate.Name == caller).Principal;

        var (result, _) = await EvaluateAsync(route, principal, targetId: _existingTarget);

        Describe(result).ShouldBe(expected);
    }

    [Theory]
    [InlineData("/api/auth/users")]
    [InlineData("/api/auth/users/{userId:guid}/roles")]
    [InlineData("/api/auth/users/{userId:guid}/roles/{role}")]
    [Trait("AC", "FEAT-003/US-5/S11")]
    public async Task Endpoint_AdminWhoWasDemotedButStillHoldsATokenSayingAdmin_IsForbidden(string route)
    {
        var database = new FakeCurrentRoleReader().Set(TestPrincipals.AdminId, RoleNames.User);

        var (result, _) = await EvaluateAsync(route, TestPrincipals.Admin(), database, _existingTarget);

        Describe(result).ShouldBe("403");
    }

    [Theory]
    [InlineData("/api/auth/users")]
    [InlineData("/api/auth/users/{userId:guid}/roles")]
    [InlineData("/api/auth/users/{userId:guid}/roles/{role}")]
    [Trait("AC", "FEAT-003/US-5/S11")]
    public async Task Endpoint_AdminWhoseAccountWasDeleted_IsForbidden(string route)
    {
        var (result, _) = await EvaluateAsync(route, TestPrincipals.Admin(), new FakeCurrentRoleReader(), _existingTarget);

        Describe(result).ShouldBe("403");
    }

    [Theory]
    [InlineData("user")]
    [InlineData("moderator")]
    [Trait("AC", "FEAT-003/US-5/S12")]
    public async Task Endpoint_NonAdmin_IsForbiddenAlikeForAnExistingAndAMissingUserId_AndNeverLooksTheTargetUp(string caller)
    {
        var principal = TestPrincipals.All().Single(candidate => candidate.Name == caller).Principal;
        var callerId = Guid.Parse(principal.FindFirst("sub")!.Value);

        var (existing, existingDatabase) = await EvaluateAsync("/api/auth/users/{userId:guid}/roles", principal, targetId: _existingTarget);
        var (missing, missingDatabase) = await EvaluateAsync("/api/auth/users/{userId:guid}/roles", principal, targetId: _missingTarget);

        Describe(existing).ShouldBe("403");
        Describe(missing).ShouldBe("403");
        existingDatabase.ReadIds.ShouldAllBe(id => id == callerId);
        missingDatabase.ReadIds.ShouldAllBe(id => id == callerId);
        existingDatabase.ReadIds.ShouldNotContain(_existingTarget);
        missingDatabase.ReadIds.ShouldNotContain(_missingTarget);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S8")]
    [Trait("AC", "FEAT-003/US-6/S10")]
    public async Task Grant_UserGrantingAdminToThemselves_IsForbiddenAndTheirRolesAreUntouched()
    {
        var database = Database();

        var (result, _) = await EvaluateAsync("/api/auth/users/{userId:guid}/roles", TestPrincipals.User(), database, TestPrincipals.AnnaId);

        Describe(result).ShouldBe("403");
        database.ReadIds.ShouldBe([TestPrincipals.AnnaId]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S7")]
    public async Task Grant_ModeratorGrantingAdminToThemselvesOrToAnyone_IsForbidden()
    {
        foreach (var target in new[] { TestPrincipals.ModeratorId, _existingTarget })
        {
            var (result, _) = await EvaluateAsync("/api/auth/users/{userId:guid}/roles", TestPrincipals.Moderator(), targetId: target);

            Describe(result).ShouldBe("403");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S9")]
    public async Task Endpoint_AdminSucceedsThroughTheBearerSchemeAlone_NoOtherSchemeAndNoAnonymousDoor()
    {
        foreach (var route in _routes)
        {
            var endpoint = _endpoints.Single(candidate => candidate.RoutePattern.RawText == route);
            var data = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().ShouldHaveSingleItem();

            data.Policy.ShouldBe(AuthPolicies.Admin);
            endpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
            await using var provider = TestAuthorization.Provider(Database());
            var policy = (await provider.GetRequiredService<IAuthorizationPolicyProvider>().GetPolicyAsync(AuthPolicies.Admin))!;
            policy.AuthenticationSchemes.ShouldBe(["Bearer"]);
        }
    }

    // ---- 401 for tokens that fail validation (expired, another key) ----

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S9")]
    public async Task AdminAccessToken_ExpiredOrSignedByAnotherKey_FailsValidationSoTheCallerIsChallenged()
    {
        using var keys = TestSigningKeys.Provider();
        var parameters = JwtValidationParametersFactory.Create(TestSigningKeys.Options(), keys);
        var handler = new JsonWebTokenHandler();
        using var foreign = RSA.Create(2048);
        var foreignPem = foreign.ExportPkcs8PrivateKeyPem();

        var expired = TestTokenFactory.Create(foreignPem, issuedAt: DateTimeOffset.UtcNow - TimeSpan.FromHours(2));
        var otherKey = TestTokenFactory.Create(foreignPem);
        var unsigned = TestTokenFactory.CreateUnsigned();

        foreach (var token in new[] { expired, otherKey, unsigned })
        {
            (await handler.ValidateTokenAsync(token, parameters)).IsValid.ShouldBeFalse();
        }
    }
}
