using System.Diagnostics.Metrics;
using AIAnimalFind.Observability;

namespace AIAnimalFind.Observability.UnitTests;

public sealed class AzureMonitorMetricAllowListTests
{
    [Theory]
    [InlineData("Microsoft.AspNetCore.Hosting", "http.server.request.duration", true)]
    [InlineData("System.Net.Http", "http.client.request.duration", true)]
    [InlineData("AIAnimalFind.Main", "main.listings.created", true)]
    [InlineData("AIAnimalFind.Auth", "anything", true)]
    [InlineData("System.Runtime", "process.runtime.dotnet.gc.collections.count", false)]
    [InlineData("Microsoft.AspNetCore.Server.Kestrel", "kestrel.active_connections", false)]
    [InlineData("Microsoft.AspNetCore.Hosting", "http.server.active_requests", false)]
    [InlineData("AIAnimalFindOther", "x", false)]
    [Trait("AC", "FEAT-021/US-5/S1")]
    public void Instruments_are_allowed_by_name_or_by_platform_meter(string meterName, string instrumentName, bool expected)
    {
        using var meter = new Meter(meterName);
        var counter = meter.CreateCounter<long>(instrumentName);

        AzureMonitorMetricAllowList.IsAllowed(counter).ShouldBe(expected);
    }
}
