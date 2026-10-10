using Auth.Api.Hosting;
using Auth.Api.Hosting.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.UnitTests.TestSupport;

/// <summary>The real authorization service with the real Auth policies and the current-role handler over a fake "database".</summary>
internal static class TestAuthorization
{
    public static ServiceProvider Provider(FakeCurrentRoleReader roles, HttpContext? httpContext = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(AuthPolicies.Configure);
        services.AddSingleton<Auth.Infrastructure.Roles.ICurrentRoleReader>(roles);
        services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = httpContext });
        services.AddScoped<IAuthorizationHandler, CurrentRoleAuthorizationHandler>();
        return services.BuildServiceProvider();
    }
}
