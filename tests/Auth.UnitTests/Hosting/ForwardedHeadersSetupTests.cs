using System.Net;
using Auth.Api.Hosting;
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

namespace Auth.UnitTests.Hosting;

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

    [Fact]
    [Trait("AC", "US-6/S4")]
    public async Task Forward_NoProxyConfigured_IgnoresSpoofedHeadersFromARemoteClient()
    {
        var context = await ForwardAsync("203.0.113.9", [], []);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.9"));
        context.Request.Scheme.ShouldBe("http");
    }

    [Fact]
    [Trait("AC", "US-6/S4")]
    public async Task Forward_RequestFromAKnownProxy_UsesTheForwardedAddressAndScheme()
    {
        var context = await ForwardAsync("203.0.113.9", ["203.0.113.9"], []);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("198.51.100.7"));
        context.Request.Scheme.ShouldBe("https");
    }

    [Fact]
    [Trait("AC", "US-6/S4")]
    public async Task Forward_RequestFromAKnownNetwork_UsesTheForwardedAddress()
    {
        var context = await ForwardAsync("203.0.113.9", [], ["203.0.113.0/24"]);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("198.51.100.7"));
    }

    [Fact]
    [Trait("AC", "US-6/S4")]
    public async Task Forward_ProxyConfigured_AClientOutsideTheListIsStillIgnored()
    {
        var context = await ForwardAsync("192.0.2.55", ["203.0.113.9"], ["10.0.0.0/8"]);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("192.0.2.55"));
    }


    [Fact]
    [Trait("AC", "US-6/S4")]
    public void WarnIfNoTrustedProxy_ProductionWithoutProxy_LogsAWarningNamingTheKeys()
    {
        var logger = new FakeLogger();

        var warned = ForwardedHeadersSetup.WarnIfNoTrustedProxy(logger, Production(), Configuration());

        warned.ShouldBeTrue();
        var record = logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        record.Level.ShouldBe(LogLevel.Warning);
        record.Id.Id.ShouldBe(3201);
        record.Message.ShouldContain("ForwardedHeaders:KnownProxies");
    }

    [Fact]
    [Trait("AC", "US-6/S4")]
    public void WarnIfNoTrustedProxy_Development_StaysSilent()
    {
        var logger = new FakeLogger();

        ForwardedHeadersSetup.WarnIfNoTrustedProxy(logger, Development(), Configuration()).ShouldBeFalse();

        logger.Collector.GetSnapshot().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("ForwardedHeaders:KnownProxies:0", "203.0.113.9")]
    [InlineData("ForwardedHeaders:KnownIPNetworks:0", "10.0.0.0/8")]
    [Trait("AC", "US-6/S4")]
    public void WarnIfNoTrustedProxy_ProductionWithAProxy_StaysSilent(string key, string value)
    {
        var logger = new FakeLogger();

        ForwardedHeadersSetup.WarnIfNoTrustedProxy(logger, Production(), Configuration((key, value))).ShouldBeFalse();

        logger.Collector.GetSnapshot().ShouldBeEmpty();
    }

    private static IHostEnvironment Production() => Environment("Production");

    private static IHostEnvironment Development() => Environment("Development");

    private static IHostEnvironment Environment(string name)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns(name);
        return environment.Object;
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(pair => new KeyValuePair<string, string?>(pair.Key, pair.Value)))
            .Build();
    [Fact]
    [Trait("AC", "US-6/S4")]
    public void Configure_Always_ForwardsOnlyForAndProtoWithOneHop()
    {
        var options = new ForwardedHeadersOptions();

        ForwardedHeadersSetup.Configure(options, [], []);

        options.ForwardedHeaders.ShouldBe(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);
        options.ForwardLimit.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "US-6/S4")]
    public void Configure_InvalidProxy_ThrowsNamingTheKey()
    {
        var exception = Should.Throw<InvalidOperationException>(() => ForwardedHeadersSetup.Configure(new ForwardedHeadersOptions(), ["not-an-ip"], []));

        exception.Message.ShouldContain("ForwardedHeaders:KnownProxies");
    }

    [Fact]
    [Trait("AC", "US-6/S4")]
    public void Configure_InvalidNetwork_ThrowsNamingTheKey()
    {
        var exception = Should.Throw<InvalidOperationException>(() => ForwardedHeadersSetup.Configure(new ForwardedHeadersOptions(), [], ["10.0.0.0/99"]));

        exception.Message.ShouldContain("ForwardedHeaders:KnownIPNetworks");
    }
}
