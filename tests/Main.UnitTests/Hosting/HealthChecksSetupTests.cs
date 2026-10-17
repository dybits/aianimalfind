using Main.Api.Hosting;
using Main.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Moq;

namespace Main.UnitTests.Hosting;

public sealed class HealthChecksSetupTests
{
    private static ServiceProvider BuildProvider(Mock<IMainDatabaseProbe> probe)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(probe.Object);
        services.AddMainHealthChecks();
        return services.BuildServiceProvider();
    }

    private static Mock<IMainDatabaseProbe> ProbeReturning(bool reachable)
    {
        var probe = new Mock<IMainDatabaseProbe>();
        probe.Setup(p => p.CanConnectAsync(It.IsAny<CancellationToken>())).ReturnsAsync(reachable);
        return probe;
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Health")]
    public async Task Readiness_DatabaseReachable_IsHealthyAndRunsOnlyTheDatabaseCheck()
    {
        using var provider = BuildProvider(ProbeReturning(true));

        var report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(HealthChecksSetup.IsReadinessCheck, TestContext.Current.CancellationToken);

        report.Status.ShouldBe(HealthStatus.Healthy);
        report.Entries.Keys.ShouldBe([MainDatabaseHealthCheck.Name]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Health")]
    public async Task Readiness_DatabaseUnreachable_IsUnhealthy()
    {
        using var provider = BuildProvider(ProbeReturning(false));

        var report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(HealthChecksSetup.IsReadinessCheck, TestContext.Current.CancellationToken);

        report.Status.ShouldBe(HealthStatus.Unhealthy);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Health")]
    public async Task Readiness_ProbeThrows_KeepsTheCauseOutOfTheDescription()
    {
        var probe = new Mock<IMainDatabaseProbe>();
        probe.Setup(p => p.CanConnectAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("connection details that must not leak"));
        using var provider = BuildProvider(probe);

        var report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(HealthChecksSetup.IsReadinessCheck, TestContext.Current.CancellationToken);

        report.Status.ShouldBe(HealthStatus.Unhealthy);
        report.Entries[MainDatabaseHealthCheck.Name].Description.ShouldBe("Database unreachable");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Health")]
    public void Options_UnhealthyIs503AndDegradedStaysUp()
    {
        var ready = HealthChecksSetup.ReadyOptions;

        ready.ResultStatusCodes[HealthStatus.Healthy].ShouldBe(200);
        ready.ResultStatusCodes[HealthStatus.Degraded].ShouldBe(200);
        ready.ResultStatusCodes[HealthStatus.Unhealthy].ShouldBe(503);
        HealthChecksSetup.LiveOptions.Predicate!.Invoke(new HealthCheckRegistration("x", _ => null!, null, null)).ShouldBeFalse();
        HealthChecksSetup.CheckTimeout.ShouldBe(TimeSpan.FromSeconds(5));
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Health")]
    public void Map_BothEndpointsAreAnonymousProbesAndStayOutOfTheDocumentation()
    {
        using var host = Main.UnitTests.TestSupport.TestApp.Create(Environments.Development, services => services.AddMainHealthChecks());
        host.MapMainHealthChecks();

        var endpoints = Main.UnitTests.TestSupport.TestApp.Endpoints(host);

        endpoints.Select(endpoint => endpoint.RoutePattern.RawText).ShouldBe(["/health", "/alive"], ignoreOrder: true);
        foreach (var endpoint in endpoints)
        {
            Main.UnitTests.TestSupport.TestApp.AllowsAnonymous(endpoint).ShouldBeTrue();
            endpoint.Metadata.GetMetadata<IExcludeFromDescriptionMetadata>()!.ExcludeFromDescription.ShouldBeTrue();
        }
    }
}
