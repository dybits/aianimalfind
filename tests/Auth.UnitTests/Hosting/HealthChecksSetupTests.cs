using Auth.Api.Hosting;
using Auth.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;

namespace Auth.UnitTests.Hosting;

public sealed class HealthChecksSetupTests
{
    private static ServiceProvider BuildProvider(Mock<IAuthDatabaseProbe> probe)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(probe.Object);
        services.AddAuthHealthChecks();
        return services.BuildServiceProvider();
    }

    private static Mock<IAuthDatabaseProbe> ProbeReturning(bool reachable)
    {
        var probe = new Mock<IAuthDatabaseProbe>();
        probe.Setup(p => p.CanConnectAsync(It.IsAny<CancellationToken>())).ReturnsAsync(reachable);
        return probe;
    }

    [Fact]
    [Trait("AC", "US-3/S1")]
    public async Task Readiness_DatabaseReachable_IsHealthy()
    {
        using var provider = BuildProvider(ProbeReturning(true));
        var service = provider.GetRequiredService<HealthCheckService>();

        var report = await service.CheckHealthAsync(HealthChecksSetup.IsReadinessCheck, TestContext.Current.CancellationToken);

        report.Status.ShouldBe(HealthStatus.Healthy);
        report.Entries.Keys.ShouldBe([AuthDatabaseHealthCheck.Name]);
    }

    [Fact]
    [Trait("AC", "US-3/S4")]
    public async Task Readiness_DatabaseUnreachable_IsUnhealthy()
    {
        using var provider = BuildProvider(ProbeReturning(false));
        var service = provider.GetRequiredService<HealthCheckService>();

        var report = await service.CheckHealthAsync(HealthChecksSetup.IsReadinessCheck, TestContext.Current.CancellationToken);

        report.Status.ShouldBe(HealthStatus.Unhealthy);
    }

    [Fact]
    [Trait("AC", "US-3/S6")]
    public async Task Readiness_ProbeThrows_KeepsTheDescriptionFixedAndTheCauseOutOfTheResponseText()
    {
        var probe = new Mock<IAuthDatabaseProbe>();
        probe.Setup(p => p.CanConnectAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("connection details that must not leak"));
        using var provider = BuildProvider(probe);
        var service = provider.GetRequiredService<HealthCheckService>();

        var report = await service.CheckHealthAsync(HealthChecksSetup.IsReadinessCheck, TestContext.Current.CancellationToken);

        report.Status.ShouldBe(HealthStatus.Unhealthy);
        var entry = report.Entries[AuthDatabaseHealthCheck.Name];
        entry.Exception.ShouldNotBeNull().Message.ShouldContain("leak");
        entry.Description.ShouldNotBeNull().ShouldNotContain("leak");
    }

    [Fact]
    [Trait("AC", "US-3/S1")]
    public void Registration_AuthDatabaseCheck_IsReadyTaggedWithFiveSecondTimeout()
    {
        using var provider = BuildProvider(ProbeReturning(true));

        var registration = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.ShouldHaveSingleItem();

        registration.Name.ShouldBe("auth-db");
        registration.Tags.ShouldContain(HealthChecksSetup.ReadyTag);
        registration.Timeout.ShouldBe(TimeSpan.FromSeconds(5));
        HealthChecksSetup.IsReadinessCheck(registration).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-3/S1")]
    public void IsReadinessCheck_CheckWithoutReadyTag_IsFalse()
    {
        var registration = new HealthCheckRegistration("other", _ => Mock.Of<IHealthCheck>(), null, ["live"]);

        HealthChecksSetup.IsReadinessCheck(registration).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-3/S1")]
    public async Task MapAuthHealthChecks_Mapped_ExposesReadyAndLiveRoutesAnonymouslyAndHiddenFromOpenApi()
    {
        await using var app = TestApp.Create(Environments.Production, services => services.AddAuthHealthChecks());

        app.MapAuthHealthChecks();

        var endpoints = TestApp.Endpoints(app);
        endpoints.Select(endpoint => endpoint.RoutePattern.RawText).ShouldBe(["/health", "/alive"], ignoreOrder: true);
        foreach (var endpoint in endpoints)
        {
            TestApp.AllowsAnonymous(endpoint).ShouldBeTrue();
            endpoint.Metadata.GetMetadata<IExcludeFromDescriptionMetadata>().ShouldNotBeNull().ExcludeFromDescription.ShouldBeTrue();
        }
    }

    [Fact]
    [Trait("AC", "US-3/S4")]
    public async Task LiveOptions_AuthDatabaseRegistration_RunsNoCheckAndNeverTouchesTheDatabase()
    {
        var probe = ProbeReturning(false);
        using var provider = BuildProvider(probe);
        var registration = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.ShouldHaveSingleItem();

        HealthChecksSetup.LiveOptions.Predicate.ShouldNotBeNull()(registration).ShouldBeFalse();

        var report = await provider.GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(HealthChecksSetup.LiveOptions.Predicate, TestContext.Current.CancellationToken);

        report.Status.ShouldBe(HealthStatus.Healthy);
        report.Entries.ShouldBeEmpty();
        probe.Verify(p => p.CanConnectAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "US-3/S6")]
    public void Options_Configured_KeepTheDefaultStatusOnlyResponseWriter()
    {
        // A custom ResponseWriter could print entries, descriptions or exceptions; the default prints the status only.
        var defaultWriter = new HealthCheckOptions().ResponseWriter;

        HealthChecksSetup.ReadyOptions.ResponseWriter.ShouldBe(defaultWriter);
        HealthChecksSetup.LiveOptions.ResponseWriter.ShouldBe(defaultWriter);
    }

    [Fact]
    [Trait("AC", "US-3/S1")]
    public void ReadyOptions_Configured_SelectsReadyChecksAndMapsUnhealthyTo503()
    {
        using var provider = BuildProvider(ProbeReturning(true));
        var registration = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.ShouldHaveSingleItem();
        var options = HealthChecksSetup.ReadyOptions;

        options.Predicate.ShouldNotBeNull()(registration).ShouldBeTrue();
        options.ResultStatusCodes[HealthStatus.Healthy].ShouldBe(200);
        options.ResultStatusCodes[HealthStatus.Unhealthy].ShouldBe(503);
    }
}
