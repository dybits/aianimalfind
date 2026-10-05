using System.Security.Claims;
using Auth.Api.Features;
using Auth.Api.Features.CurrentUser;
using Auth.Api.Features.Register;
using Auth.Api.Hosting;
using Auth.Infrastructure.Identity;
using Auth.UnitTests.Hosting;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Auth.UnitTests.Authorization;

/// <summary>
/// The authorization matrix of every Auth endpoint for an anonymous caller, a User, another User, a Moderator and an
/// Admin. The endpoints are mapped on a never-started host; each endpoint's own metadata is evaluated with the real
/// authorization service and the real policies.
/// </summary>
public sealed class AuthorizationMatrixTests : IAsyncLifetime
{
    private static readonly string[] _anonymousRoutes =
        ["/api/auth/register", "/api/auth/login", "/api/auth/refresh", "/.well-known/jwks.json"];

    private static readonly string[] _protectedRoutes = ["/api/auth/logout", "/api/auth/me"];

    private WebApplication _app = null!;
    private List<RouteEndpoint> _endpoints = [];
    private ServiceProvider _authorization = null!;

    public ValueTask InitializeAsync()
    {
        _app = TestApp.Create(Environments.Development, services => services.AddAuthOpenApi());
        _app.MapAuthEndpoints();
        _endpoints = TestApp.Endpoints(_app);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(AuthPolicies.Configure);
        _authorization = services.BuildServiceProvider();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _authorization.DisposeAsync();
        await _app.DisposeAsync();
    }

    private async Task<bool> IsAllowedAsync(string route, ClaimsPrincipal caller)
    {
        var metadata = _endpoints.Single(endpoint => endpoint.RoutePattern.RawText == route).Metadata;
        if (metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return true;
        }

        var authorization = _authorization.GetRequiredService<IAuthorizationService>();
        foreach (var data in metadata.GetOrderedMetadata<IAuthorizeData>())
        {
            var result = await authorization.AuthorizeAsync(caller, null, data.Policy!);
            if (!result.Succeeded)
            {
                return false;
            }
        }

        return true;
    }

    public static TheoryData<string, string, bool> Matrix()
    {
        var data = new TheoryData<string, string, bool>();
        var callers = new[] { "anonymous", "user", "other user", "moderator", "admin" };
        foreach (var route in _anonymousRoutes)
        {
            foreach (var caller in callers)
            {
                data.Add(route, caller, true);
            }
        }

        foreach (var route in _protectedRoutes)
        {
            foreach (var caller in callers)
            {
                data.Add(route, caller, caller != "anonymous");
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    [Trait("AC", "US-4/S8")]
    [Trait("AC", "US-8/S6")]
    [Trait("AC", "US-7/S2")]
    public async Task Endpoint_Caller_IsAllowedOnlyAsDocumented(string route, string caller, bool expected)
    {
        var principal = TestPrincipals.All().Single(candidate => candidate.Name == caller).Principal;

        (await IsAllowedAsync(route, principal)).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "US-9/S3")]
    public async Task Endpoints_Moderator_AndAdmin_HaveNoMoreAccessThanAUser()
    {
        foreach (var route in _anonymousRoutes.Concat(_protectedRoutes))
        {
            var user = await IsAllowedAsync(route, TestPrincipals.User());

            (await IsAllowedAsync(route, TestPrincipals.Moderator())).ShouldBe(user, route);
            (await IsAllowedAsync(route, TestPrincipals.Admin())).ShouldBe(user, route);
        }
    }

    [Fact]
    [Trait("AC", "US-9/S3")]
    public void Endpoints_Mapped_NoneUsesARoleBasedPolicyOrRoles()
    {
        var authorizeData = _endpoints.SelectMany(endpoint => endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()).ToList();

        authorizeData.Select(data => data.Policy).Distinct().ShouldBe([AuthPolicies.Authenticated]);
        authorizeData.ShouldAllBe(data => string.IsNullOrEmpty(data.Roles));
    }

    [Fact]
    [Trait("AC", "US-9/S3")]
    public void Register_Contract_CannotCarryARoleAndDoesNotDependOnTheCaller()
    {
        typeof(RegisterRequest).GetProperties().Select(property => property.Name).ShouldBe([nameof(RegisterRequest.Email), nameof(RegisterRequest.Password)], ignoreOrder: true);
        typeof(RegisterHandler).GetMethod(nameof(RegisterHandler.HandleAsync))!.GetParameters()
            .ShouldNotContain(parameter => parameter.ParameterType == typeof(ClaimsPrincipal));
    }

    [Fact]
    [Trait("AC", "US-7/S5")]
    public async Task Me_AnyCaller_SeesOnlyTheirOwnAccount()
    {
        using var identity = TestIdentity.Create();
        var handler = new MeHandler(identity.UserManager);
        var accounts = new Dictionary<string, AppUser>
        {
            ["user"] = await identity.AddUserAsync("anna.k@example.com", "Sunny-Meadow-42"),
            ["other user"] = await identity.AddUserAsync("ben@example.com", "Sunny-Meadow-42"),
            ["moderator"] = await identity.AddUserAsync("mo@example.com", "Sunny-Meadow-42", RoleNames.Moderator),
            ["admin"] = await identity.AddUserAsync("ad@example.com", "Sunny-Meadow-42", RoleNames.Admin),
        };

        foreach (var (caller, account) in accounts)
        {
            var principal = TestPrincipals.Authenticated(account.Id, account.Email!, identity.Store.RolesOf(account.Id).ToArray());

            var body = (await handler.HandleAsync(principal, TestContext.Current.CancellationToken)).Result.ShouldBeOfType<Ok<MeResponse>>().Value!;

            body.Id.ShouldBe(account.Id, caller);
            body.Email.ShouldBe(account.Email, caller);
        }
    }
}
