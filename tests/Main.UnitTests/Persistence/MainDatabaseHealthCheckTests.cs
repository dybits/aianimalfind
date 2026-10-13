using Main.Infrastructure.Persistence;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Main.UnitTests.Persistence;

public sealed class MainDatabaseHealthCheckTests
{
    private static Mock<IMainDatabaseProbe> ProbeThrowing(Exception exception)
    {
        var probe = new Mock<IMainDatabaseProbe>();
        probe.Setup(p => p.CanConnectAsync(It.IsAny<CancellationToken>())).ThrowsAsync(exception);
        return probe;
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Health")]
    public async Task CheckHealthAsync_CancellationRequested_DoesNotSwallowTheCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var probe = ProbeThrowing(new OperationCanceledException(cancellation.Token));
        var check = new MainDatabaseHealthCheck(probe.Object, new FakeLogger<MainDatabaseHealthCheck>());

        await Should.ThrowAsync<OperationCanceledException>(() => check.CheckHealthAsync(new HealthCheckContext(), cancellation.Token));
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Health")]
    public async Task CheckHealthAsync_ProbeFails_ReturnsFixedDescriptionAttachesTheCauseAndLogsAWarning()
    {
        var failure = new TimeoutException("host=db.internal");
        var logger = new FakeLogger<MainDatabaseHealthCheck>();
        var check = new MainDatabaseHealthCheck(ProbeThrowing(failure).Object, logger);

        var result = await check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(HealthStatus.Unhealthy);
        result.Description.ShouldBe("Database unreachable");
        result.Exception.ShouldBeSameAs(failure);
        var record = logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldNotContain("db.internal");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Health")]
    public async Task CheckHealthAsync_ProbeReportsUnreachable_IsUnhealthyWithoutAnException()
    {
        var probe = new Mock<IMainDatabaseProbe>();
        probe.Setup(p => p.CanConnectAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var check = new MainDatabaseHealthCheck(probe.Object, new FakeLogger<MainDatabaseHealthCheck>());

        var result = await check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(HealthStatus.Unhealthy);
        result.Exception.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Health")]
    public async Task CheckHealthAsync_ProbeConnects_IsHealthy()
    {
        var probe = new Mock<IMainDatabaseProbe>();
        probe.Setup(p => p.CanConnectAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var check = new MainDatabaseHealthCheck(probe.Object, new FakeLogger<MainDatabaseHealthCheck>());

        var result = await check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(HealthStatus.Healthy);
    }

    [Fact]
    public void Name_IsMainDb()
    {
        MainDatabaseHealthCheck.Name.ShouldBe("main-db");
    }
}
