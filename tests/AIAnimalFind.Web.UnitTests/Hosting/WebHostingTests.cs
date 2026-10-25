using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>The composition of the host, built but never started (no server, no port, no network).</summary>
public sealed class WebHostingTests
{
    private static ServiceProvider Services(params (string Key, string? Value)[] settings)
    {
        // A valid Main address is part of every configuration; a test overrides or removes it by naming the key.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>("MainApi:BaseUrl", "https://localhost:7301/"), .. settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value))])
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddWeb(configuration);
        return services.BuildServiceProvider();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S7")]
    public void ConfigureKestrel_HidesTheServerHeaderAndBoundsTheBody()
    {
        var options = new KestrelServerOptions();

        WebHostingExtensions.ConfigureKestrel(options);

        options.AddServerHeader.ShouldBeFalse();
        options.Limits.MaxRequestBodySize.ShouldBe(32 * 1024);
        Should.Throw<ArgumentNullException>(() => WebHostingExtensions.ConfigureKestrel(null!));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S5")]
    public void ConfigureLogging_ReplacesTheProvidersWithJsonConsole()
    {
        var services = new ServiceCollection();
        services.AddLogging(logging =>
        {
            logging.AddDebug();
            logging.ConfigureLogging();
        });

        using var provider = services.BuildServiceProvider();
        var providers = provider.GetServices<ILoggerProvider>().Select(p => p.GetType().Name).ToList();

        providers.ShouldBe(["ConsoleLoggerProvider"]);
        Should.Throw<ArgumentNullException>(() => WebHostingExtensions.ConfigureLogging(null!));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void EnsureOptionsAreValid_MissingAuthAddress_FailsNamingOnlyTheKey()
    {
        using var provider = Services();

        var failure = Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid);

        failure.Failures.ShouldHaveSingleItem().ShouldBe("AuthApi:BaseUrl is required.");
        StartupFailureReporter.TryDescribe(failure, out var message).ShouldBeTrue();
        message.ShouldBe("AuthApi:BaseUrl is required.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void EnsureOptionsAreValid_EmptyAuthAddressFromTheCommandLine_FailsNamingOnlyTheKey()
    {
        using var provider = Services(("AuthApi:BaseUrl", string.Empty));

        Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid).Failures.ShouldHaveSingleItem().ShouldContain("AuthApi:BaseUrl");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void EnsureOptionsAreValid_InvalidSessionSetting_FailsNamingOnlyTheKey()
    {
        using var provider = Services(("AuthApi:BaseUrl", "https://localhost:7101/"), ("Session:RefreshFailureBackoff", "00:00:01"));

        var failure = Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid);

        failure.Failures.ShouldHaveSingleItem().ShouldContain("Session:RefreshFailureBackoff");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void EnsureOptionsAreValid_GoogleEnabledWithoutClientId_FailsNamingOnlyTheKeys()
    {
        using var provider = Services(("AuthApi:BaseUrl", "https://localhost:7101/"), ("Authentication:Google:Enabled", "true"));

        var failure = Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid);

        failure.Failures.ShouldHaveSingleItem().ShouldContain("Authentication:Google:ClientId");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S9")]
    public void AddWeb_GoogleIsOffUnlessConfigured()
    {
        using var provider = Services(("AuthApi:BaseUrl", "https://localhost:7101/"));

        provider.GetRequiredService<IOptions<GoogleOptions>>().Value.Enabled.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void EnsureOptionsAreValid_ValidSettings_Passes()
    {
        using var provider = Services(("AuthApi:BaseUrl", "https://localhost:7101/"));

        Should.NotThrow(provider.EnsureOptionsAreValid);
        provider.GetRequiredService<IOptions<AuthApiOptions>>().Value.Timeout.ShouldBe(TimeSpan.FromSeconds(65));
        provider.GetRequiredService<IOptions<AIAnimalFind.Web.Auth.SessionOptions>>().Value.RefreshBeforeExpiry.ShouldBe(TimeSpan.FromMinutes(1));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void AddWeb_RegistersTheAuthClientAndTheSessionServices()
    {
        using var provider = Services(("AuthApi:BaseUrl", "https://localhost:7101/"));
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IAuthApiClient>().ShouldBeOfType<AuthApiClient>();
        scope.ServiceProvider.GetRequiredService<ISignInService>().ShouldBeOfType<SignInService>();
        scope.ServiceProvider.GetRequiredService<RedirectManager>().ShouldNotBeNull();
        provider.GetRequiredService<ISessionRefreshCoordinator>().ShouldBeOfType<SessionRefreshCoordinator>();
        provider.GetRequiredService<SessionTicketFactory>().ShouldNotBeNull();
        provider.GetRequiredService<TimeProvider>().ShouldBe(TimeProvider.System);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void AddWeb_NullArguments_Throw()
    {
        Should.Throw<ArgumentNullException>(() => WebHostingExtensions.AddWeb(null!, new ConfigurationBuilder().Build()));
        Should.Throw<ArgumentNullException>(() => new ServiceCollection().AddWeb(null!));
        Should.Throw<ArgumentNullException>(() => WebHostingExtensions.EnsureOptionsAreValid(null!));
        Should.Throw<ArgumentNullException>(() => WebHostingExtensions.UseWeb(null!));
        Should.Throw<ArgumentNullException>(() => SessionAuthenticationExtensions.AddSessionAuthentication(null!));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public async Task UseWeb_BuildsThePipelineAndMapsThePagesAndTheSignOutEndpoint()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(Program).Assembly.GetName().Name, EnvironmentName = "Development" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["AuthApi:BaseUrl"] = "https://localhost:7101/" });
        builder.Logging.ClearProviders();
        builder.Services.AddWeb(builder.Configuration);
        await using var app = builder.Build();

        app.UseWeb();
        var pipeline = ((IApplicationBuilder)app).Build();

        pipeline.ShouldNotBeNull();
        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().Select(e => e.RoutePattern.RawText).ToList();
        routes.ShouldContain("/account/logout");
        routes.ShouldContain("/login");
        routes.ShouldContain("/register");
        routes.ShouldContain("/account");
        routes.ShouldContain("/admin");
        routes.ShouldContain("/access-denied");
        routes.ShouldContain("/error");
        routes.ShouldContain("/not-found");
        routes.ShouldContain("/");
    }

    private static async Task<List<RouteEndpoint>> MappedEndpointsAsync(params (string Key, string Value)[] settings)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(Program).Assembly.GetName().Name, EnvironmentName = "Development" });
        var values = new Dictionary<string, string?> { ["AuthApi:BaseUrl"] = "https://localhost:7101/" };
        foreach (var (key, value) in settings)
        {
            values[key] = value;
        }

        builder.Configuration.AddInMemoryCollection(values);
        builder.Logging.ClearProviders();
        builder.Services.AddWeb(builder.Configuration);
        await using var app = builder.Build();
        app.UseWeb();
        return [.. ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()];
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S9")]
    public async Task UseWeb_GoogleDisabled_DoesNotMapTheGoogleEndpoint()
    {
        var endpoints = await MappedEndpointsAsync(("Authentication:Google:Enabled", "false"));

        endpoints.Select(e => e.RoutePattern.RawText).ShouldNotContain("/account/google");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S1")]
    public async Task UseWeb_GoogleEnabled_MapsTheAnonymousPostOnlyGoogleEndpoint()
    {
        var endpoints = await MappedEndpointsAsync(
            ("Authentication:Google:Enabled", "true"),
            ("Authentication:Google:ClientId", "729125883378-vd577nc3pg89euvahc5hglee0gk50bpp.apps.googleusercontent.com"));

        var google = endpoints.Single(e => e.RoutePattern.RawText == "/account/google");
        google.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.IHttpMethodMetadata>()!.HttpMethods.ShouldBe(["POST"]);
        google.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>().ShouldNotBeNull();
        google.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>().ShouldBeNull();
        google.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.IExcludeFromDescriptionMetadata>()!.ExcludeFromDescription.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S2")]
    public async Task UseWeb_MapsThePlaceSearchEndpointForSignedInPeopleOnly_AlsoWhenGeocodingIsOff()
    {
        var endpoints = await MappedEndpointsAsync(("Geocoding:Enabled", "false"));

        var search = endpoints.Single(e => e.RoutePattern.RawText == "/places/search");
        search.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.IHttpMethodMetadata>()!.HttpMethods.ShouldBe(["POST"]);
        search.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>().ShouldNotBeNull();
        search.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>().ShouldBeNull();
    }
}
