using Auth.Infrastructure.Persistence;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Moq;

namespace Auth.UnitTests.Persistence;

public sealed class AuthDatabaseHealthCheckTests
{
    [Fact]
    [Trait("AC", "US-3/S4")]
    public async Task CheckHealthAsync_CancellationRequested_DoesNotSwallowTheCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var probe = new Mock<IAuthDatabaseProbe>();
        probe.Setup(p => p.CanConnectAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException(cancellation.Token));
        var check = new AuthDatabaseHealthCheck(probe.Object);

        await Should.ThrowAsync<OperationCanceledException>(
            () => check.CheckHealthAsync(new HealthCheckContext(), cancellation.Token));
    }

    [Fact]
    [Trait("AC", "US-3/S4")]
    public async Task CheckHealthAsync_ProbeFails_ReturnsFixedUnhealthyDescription()
    {
        var probe = new Mock<IAuthDatabaseProbe>();
        probe.Setup(p => p.CanConnectAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("host=db.internal"));
        var check = new AuthDatabaseHealthCheck(probe.Object);

        var result = await check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(HealthStatus.Unhealthy);
        result.Description.ShouldBe("Database unreachable");
        result.Exception.ShouldBeNull();
    }
}
