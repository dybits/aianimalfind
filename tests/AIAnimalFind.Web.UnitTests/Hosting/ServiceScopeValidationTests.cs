using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.Hosting.ColdStart;
using AIAnimalFind.Web.Main;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>
/// FEAT-033: the Development scope checks (ValidateScopes, ValidateOnBuild) must pass for the real registrations. A singleton that captures
/// a scoped service (the cold-start budget of a request) crashed /register and /login in Development with HTTP 500.
/// </summary>
public sealed class ServiceScopeValidationTests
{
    /// <summary>Framework-only singletons are not app-owned and may need a running host; they are skipped by namespace.</summary>
    private static readonly string[] _frameworkNamespaces = ["Microsoft.", "System."];

    /// <summary>The real host builder in Development, with the framework's scope validation switched on explicitly.</summary>
    internal static WebApplication BuildApp(Action<IServiceCollection>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(Program).Assembly.GetName().Name, EnvironmentName = "Development" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AuthApi:BaseUrl"] = "https://localhost:7101/",
            ["MainApi:BaseUrl"] = "https://localhost:7301/",
        });
        builder.Logging.ClearProviders();
        builder.Host.UseDefaultServiceProvider(o =>
        {
            o.ValidateScopes = true;
            o.ValidateOnBuild = true;
        });
        builder.Services.AddWeb(builder.Configuration);
        configure?.Invoke(builder.Services);
        return builder.Build();
    }

    [Fact]
    [Trait("AC", "FEAT-033/US-1/S1")]
    [Trait("AC", "FEAT-033/US-1/S2")]
    [Trait("AC", "FEAT-033/US-1/S4")]
    public async Task AScope_ResolvesTheSessionAndClientServices_WithScopeValidationOn()
    {
        await using var app = BuildApp();
        using var scope = app.Services.CreateScope();
        var services = scope.ServiceProvider;

        Should.NotThrow(() => services.GetRequiredService<SessionCookieEvents>());
        Should.NotThrow(() => services.GetRequiredService<ISessionRefreshCoordinator>());
        Should.NotThrow(() => services.GetRequiredService<ISignInService>());
        Should.NotThrow(() => services.GetRequiredService<IAuthApiClient>());
        Should.NotThrow(() => services.GetRequiredService<IMainApiClient>());
    }

    [Fact]
    [Trait("AC", "FEAT-033/US-1/S1")]
    public async Task EveryAppSingleton_ResolvesFromTheRoot_WithoutCapturingAScopedService()
    {
        var descriptors = new List<ServiceDescriptor>();
        await using var app = BuildApp(services => descriptors.AddRange(services));
        var provider = app.Services;

        var appSingletons = descriptors
            .Where(d => d.Lifetime == ServiceLifetime.Singleton
                && !d.ServiceType.IsGenericTypeDefinition
                && d.ServiceType.Namespace is { } ns
                && !_frameworkNamespaces.Any(f => ns.StartsWith(f, StringComparison.Ordinal))
                && d.ServiceType.Assembly == typeof(SessionRefreshState).Assembly)
            .Select(d => d.ServiceType)
            .Distinct()
            .ToList();

        appSingletons.ShouldContain(typeof(SessionRefreshState));
        appSingletons.ShouldContain(typeof(ColdStartWaker));
        appSingletons.ShouldContain(typeof(ColdStartGate));
        foreach (var type in appSingletons)
        {
            Should.NotThrow(() => provider.GetRequiredService(type), $"{type.Name} must not depend on a scoped service");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-033/US-1/S1")]
    public async Task TheColdStartContext_FromTheRoot_Throws_SoTheValidationIsReallyOn()
    {
        await using var app = BuildApp();

        Should.Throw<InvalidOperationException>(() => app.Services.GetRequiredService<ColdStartContext>());
    }
}
