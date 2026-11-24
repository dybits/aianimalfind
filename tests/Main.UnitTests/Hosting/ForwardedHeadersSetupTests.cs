using System.Net;
using Main.Api.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Hosting;

public sealed class ForwardedHeadersSetupTests
{
    private static async Task<DefaultHttpContext> ForwardAsync(string remoteIp, string[] proxies, string[] networks)
    {
        var options = new ForwardedHeadersOptions();
        ForwardedHeadersSetup.Configure(options, proxies, networks);
        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance, Options.Create(options));

        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
        context.Request.Headers["X-Forwarded-For"] = "198.51.100.7";
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        context.Request.Scheme = "http";

        await middleware.Invoke(context);
        return context;
    }

    private static IHostEnvironment Environment(string name)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns(name);
        return environment.Object;
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S7")]
    public async Task Forward_NoProxyConfigured_IgnoresSpoofedHeadersFromARemoteClient()
    {
        var context = await ForwardAsync("203.0.113.9", [], []);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.9"));
        context.Request.Scheme.ShouldBe("http");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S7")]
    public async Task Forward_NoProxyConfigured_TrustsTheLoopbackProxyWhichIsWebOnTheSameMachine()
    {
        var context = await ForwardAsync("127.0.0.1", [], []);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("198.51.100.7"));
    }

    [Fact]
    public async Task Forward_RequestFromAKnownProxyOrNetwork_UsesTheForwardedAddressAndScheme()
    {
        var byProxy = await ForwardAsync("203.0.113.9", ["203.0.113.9"], []);
        var byNetwork = await ForwardAsync("192.168.9.9", [], ["192.168.9.0/24"]);

        byProxy.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("198.51.100.7"));
        byProxy.Request.Scheme.ShouldBe("https");
        byNetwork.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("198.51.100.7"));
    }

    [Fact]
    public async Task Forward_ProxyConfigured_AClientOutsideTheListIsStillIgnored()
    {
        var context = await ForwardAsync("192.0.2.55", ["203.0.113.9"], ["10.0.0.0/8"]);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("192.0.2.55"));
    }

    [Fact]
    public void Configure_InvalidAddressOrNetwork_FailsNamingTheKeyOnly()
    {
        var badProxy = Should.Throw<InvalidOperationException>(() => ForwardedHeadersSetup.Configure(new ForwardedHeadersOptions(), ["not-an-ip-secret"], []));
        var badNetwork = Should.Throw<InvalidOperationException>(() => ForwardedHeadersSetup.Configure(new ForwardedHeadersOptions(), [], ["10.0.0.0/99-secret"]));

        badProxy.Message.ShouldContain("ForwardedHeaders:KnownProxies");
        badProxy.Message.ShouldNotContain("secret");
        badNetwork.Message.ShouldContain("ForwardedHeaders:KnownIPNetworks");
        badNetwork.Message.ShouldNotContain("secret");
    }

    [Fact]
    public void WarnIfNoTrustedProxy_ProductionWithoutProxy_LogsAWarningNamingTheKeys()
    {
        var logger = new FakeLogger();

        ForwardedHeadersSetup.WarnIfNoTrustedProxy(logger, Environment("Production"), Configuration()).ShouldBeTrue();

        var record = logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldContain("ForwardedHeaders:KnownProxies");
    }

    [Fact]
    public void WarnIfNoTrustedProxy_DevelopmentOrWithProxy_IsSilent()
    {
        var logger = new FakeLogger();

        ForwardedHeadersSetup.WarnIfNoTrustedProxy(logger, Environment("Development"), Configuration()).ShouldBeFalse();
        ForwardedHeadersSetup.WarnIfNoTrustedProxy(logger, Environment("Production"), Configuration(("ForwardedHeaders:KnownProxies:0", "203.0.113.9"))).ShouldBeFalse();
        ForwardedHeadersSetup.WarnIfNoTrustedProxy(logger, Environment("Production"), Configuration(("ForwardedHeaders:KnownIPNetworks:0", "10.0.0.0/8"))).ShouldBeFalse();

        logger.Collector.Count.ShouldBe(0);
    }
}
