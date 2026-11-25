using AIAnimalFind.Web.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>Host filtering (FEAT-018, US-4/S2): when <c>AllowedHosts</c> is the Web address, any other <c>Host</c> header is answered 400 by the framework middleware.</summary>
public sealed class HostFilteringTests
{
    private const string Fqdn = "ca-aianimalfind-web-dev-sdc2.example.azurecontainerapps.io";

    private static async Task<int> StatusForAsync(string allowedHosts, string host)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(Program).Assembly.GetName().Name, EnvironmentName = "Production" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["AllowedHosts"] = allowedHosts });
        builder.Logging.ClearProviders();
        await using var app = builder.Build();

        // The framework reads AllowedHosts into HostFilteringOptions; Web adds no host handling of its own, so this is the middleware the app runs.
        var options = app.Services.GetRequiredService<IOptions<HostFilteringOptions>>().Value;
        var monitor = new Mock<IOptionsMonitor<HostFilteringOptions>>();
        monitor.SetupGet(m => m.CurrentValue).Returns(options);
        var reached = false;
        var middleware = new HostFilteringMiddleware(_ => { reached = true; return Task.CompletedTask; }, NullLogger<HostFilteringMiddleware>.Instance, monitor.Object);

        var context = new DefaultHttpContext();
        context.Request.Host = new HostString(host);
        await middleware.Invoke(context);

        return reached ? 200 : context.Response.StatusCode;
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-4/S2")]
    public async Task OwnHost_IsServed() => (await StatusForAsync(Fqdn, Fqdn)).ShouldBe(200);

    [Fact]
    [Trait("AC", "FEAT-018/US-4/S2")]
    public async Task OtherHost_IsAnswered400() => (await StatusForAsync(Fqdn, "evil.example")).ShouldBe(400);

    [Fact]
    [Trait("AC", "FEAT-018/US-4/S2")]
    public async Task Wildcard_WouldServeAnyHost_WhichIsWhyTheGuardRefusesItHosted() => (await StatusForAsync("*", "evil.example")).ShouldBe(200);

    [Fact]
    [Trait("AC", "FEAT-018/US-4/S2")]
    public void TheHostedGuard_RefusesTheWildcard_SoTheLastCaseCannotHappenHosted()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["AllowedHosts"] = "*" }).Build();
        var environment = new Mock<Microsoft.Extensions.Hosting.IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns("Production");

        Should.Throw<StartupConfigurationException>(() => HostedConfigurationGuard.Ensure(configuration, environment.Object));
    }
}
