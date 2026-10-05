using Auth.Infrastructure.Persistence;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Auth.UnitTests.Persistence;

public sealed class AuthDatabaseHealthCheckTests
{
    private static Mock<IAuthDatabaseProbe> ProbeThrowing(Exception exception)
    {
        var probe = new Mock<IAuthDatabaseProbe>();
        probe.Setup(p => p.CanConnectAsync(It.IsAny<CancellationToken>())).ThrowsAsync(exception);
        return probe;
    }

    [Fact]
    [Trait("AC", "US-3/S4")]
    public async Task CheckHealthAsync_CancellationRequested_DoesNotSwallowTheCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var probe = ProbeThrowing(new OperationCanceledException(cancellation.Token));
        var check = new AuthDatabaseHealthCheck(probe.Object, new FakeLogger<AuthDatabaseHealthCheck>());

        await Should.ThrowAsync<OperationCanceledException>(
            () => check.CheckHealthAsync(new HealthCheckContext(), cancellation.Token));
    }

    [Fact]
    [Trait("AC", "US-3/S6")]
    public async Task CheckHealthAsync_ProbeFails_ReturnsFixedDescriptionAndAttachesTheCause()
    {
        var failure = new TimeoutException("host=db.internal");
        var check = new AuthDatabaseHealthCheck(ProbeThrowing(failure).Object, new FakeLogger<AuthDatabaseHealthCheck>());

        var result = await check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(HealthStatus.Unhealthy);
        result.Description.ShouldBe("Database unreachable");
        result.Exception.ShouldBeSameAs(failure);
    }

    [Fact]
    [Trait("AC", "US-3/S4")]
    public async Task CheckHealthAsync_ProbeFails_LogsTheCauseAsAWarning()
    {
        var failure = new TimeoutException("host=db.internal");
        var logger = new FakeLogger<AuthDatabaseHealthCheck>();
        var check = new AuthDatabaseHealthCheck(ProbeThrowing(failure).Object, logger);

        await check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        var record = logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        record.Level.ShouldBe(LogLevel.Warning);
        record.Exception.ShouldBeSameAs(failure);
        record.Message.ShouldNotContain("db.internal");
    }

    [Fact]
    [Trait("AC", "US-3/S4")]
    public async Task CheckHealthAsync_ProbeReportsUnreachable_IsUnhealthyWithoutAnException()
    {
        var probe = new Mock<IAuthDatabaseProbe>();
        probe.Setup(p => p.CanConnectAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var check = new AuthDatabaseHealthCheck(probe.Object, new FakeLogger<AuthDatabaseHealthCheck>());

        var result = await check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(HealthStatus.Unhealthy);
        result.Exception.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "US-3/S1")]
    public async Task CheckHealthAsync_ProbeConnects_IsHealthy()
    {
        var probe = new Mock<IAuthDatabaseProbe>();
        probe.Setup(p => p.CanConnectAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var check = new AuthDatabaseHealthCheck(probe.Object, new FakeLogger<AuthDatabaseHealthCheck>());

        var result = await check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(HealthStatus.Healthy);
    }
}
