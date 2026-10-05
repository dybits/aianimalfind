using System.Diagnostics.Metrics;
using Auth.Infrastructure.Audit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Auth.UnitTests.TestSupport;

/// <summary>
/// A real <see cref="AuthAudit"/> wired to a log collector (every log record of the harness's logger factory is
/// captured), a fixed client IP and real metrics. Nothing is written anywhere else.
/// </summary>
internal sealed class AuditHarness : IDisposable
{
    public const string ClientIp = "203.0.113.7";

    private readonly ServiceProvider _metricsProvider;

    public AuditHarness()
    {
        Logs = new FakeLogCollector();
        LoggerFactory = Microsoft.Extensions.Logging.LoggerFactory.Create(builder => builder
            .SetMinimumLevel(LogLevel.Trace)
            .AddProvider(new FakeLoggerProvider(Logs)));

        _metricsProvider = new ServiceCollection().AddMetrics().BuildServiceProvider();
        MeterFactory = _metricsProvider.GetRequiredService<IMeterFactory>();

        var clientIp = new Mock<IClientIpAccessor>();
        clientIp.Setup(accessor => accessor.GetClientIp()).Returns(ClientIp);
        ClientIpAccessor = clientIp.Object;

        Audit = new AuthAudit(LoggerFactory, ClientIpAccessor, new AuthMetrics(MeterFactory));
    }

    public FakeLogCollector Logs { get; }

    public ILoggerFactory LoggerFactory { get; }

    public IMeterFactory MeterFactory { get; }

    public IClientIpAccessor ClientIpAccessor { get; }

    public AuthAudit Audit { get; }

    /// <summary>The audit records only (category <c>AIAnimalFind.Auth.Audit</c>).</summary>
    public IReadOnlyList<FakeLogRecord> AuditRecords =>
        [.. Logs.GetSnapshot().Where(record => record.Category == AuthAudit.Category)];

    public MetricCollector<long> Collect(string instrument) => new(MeterFactory, AuthMetrics.MeterName, instrument);

    public void Dispose()
    {
        LoggerFactory.Dispose();
        _metricsProvider.Dispose();
    }
}
