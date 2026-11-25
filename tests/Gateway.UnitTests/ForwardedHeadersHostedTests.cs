using System.Net;
using Gateway.Api.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Gateway.UnitTests;

/// <summary>
/// Hosted forwarded-headers behaviour (FEAT-018, ADR-0028): private ranges plus a hop limit, the walk stops at the first public address, trust-all
/// and an unsafe limit are refused at start-up with a value-free message, IPv4-mapped peers are trusted. One copy of this class per app.
/// </summary>
public sealed class ForwardedHeadersHostedTests
{
    private static readonly string[] _privateRanges = ["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "100.64.0.0/10", "fc00::/7"];

    private static async Task<DefaultHttpContext> ForwardAsync(string remoteIp, string? forwardedFor, string[] networks, int limit, string? proto = null)
    {
        var options = new ForwardedHeadersOptions();
        ForwardedHeadersSetup.Configure(options, [], networks, limit);
        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance, Options.Create(options));

        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
        if (forwardedFor is not null)
        {
            context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        }

        if (proto is not null)
        {
            context.Request.Headers["X-Forwarded-Proto"] = proto;
        }

        context.Request.Scheme = "http";
        await middleware.Invoke(context);
        return context;
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(pair => new KeyValuePair<string, string?>(pair.Key, pair.Value))).Build();

    [Fact]
    [Trait("AC", "FEAT-018/US-3/S4")]
    public async Task Default_NothingConfigured_TrustsLoopbackOnly()
    {
        var fromLoopback = await ForwardAsync("127.0.0.1", "203.0.113.5", [], 1);
        var fromPrivate = await ForwardAsync("10.0.0.9", "203.0.113.5", [], 1);

        fromLoopback.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.5"));
        fromPrivate.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("10.0.0.9"), "Development stays loopback-only: a private peer is not trusted by default");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-3/S1")]
    public async Task PrivateRanges_Limit2_ThroughTheIngressAndOneApp_YieldsTheBrowserAddress()
    {
        var context = await ForwardAsync("10.0.0.9", "spoof, 203.0.113.5, 10.0.0.7", _privateRanges, 2);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.5"));
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-3/S1")]
    public async Task PrivateRanges_Limit1_ReadsOnlyTheRightmostEntry_JunkToTheLeftIsNeverRead()
    {
        var context = await ForwardAsync("10.0.0.9", "not-an-ip, 198.51.100.1, 203.0.113.5", _privateRanges, 1, proto: "https");

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.5"));
        context.Request.Scheme.ShouldBe("https");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-3/S5")]
    public async Task PrivateRanges_Limit2_AttackerThroughTheIngress_WalkStopsAtTheFirstPublicAddress()
    {
        var context = await ForwardAsync("10.0.0.9", "198.51.100.200, 198.51.100.201, 203.0.113.77", _privateRanges, 2);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.77"), "the entries the attacker wrote to the left are never read");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-2/S3")]
    public async Task PrivateRanges_Limit2_AttackerEntryThenPrivateHop_StopsAtTheFirstPublicAddress()
    {
        var context = await ForwardAsync("10.0.0.9", "1.2.3.4, 10.0.0.5, 203.0.113.77", _privateRanges, 2);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.77"));
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-3/S5")]
    public async Task DirectRequestFromAPublicPeer_WithASpoofedHeader_KeepsTheConnectingAddress()
    {
        var context = await ForwardAsync("203.0.113.50", "198.51.100.1, 10.0.0.7", _privateRanges, 2);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.50"));
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-3/S3")]
    public async Task Ipv4MappedPrivatePeer_IsTrusted()
    {
        var context = await ForwardAsync("::ffff:10.1.2.3", "203.0.113.5", _privateRanges, 1);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.5"));
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-3/S3")]
    public async Task Ipv6UniqueLocalPeer_IsTrusted()
    {
        var context = await ForwardAsync("fd12:3456::1", "203.0.113.5", _privateRanges, 1);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.5"));
    }

    // M4 (FEAT-019 post-merge): hosted limit is 3 in every app. A request that wakes an app from zero gets one more private platform hop
    // (100.100.0.x) to the right of the browser address; with the old limits the walk ended inside private space and the audit showed 100.100.0.103.

    [Fact]
    [Trait("AC", "FEAT-019/US-2")]
    public async Task HostedLimit3_ColdStartWithAnExtraPlatformHop_StillYieldsTheBrowserAddress()
    {
        var context = await ForwardAsync("100.100.0.7", "203.0.113.5, 100.100.0.9, 100.100.0.103", _privateRanges, 3);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.5"));
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-2")]
    public async Task HostedLimit3_WarmRequest_StillYieldsTheBrowserAddress()
    {
        var context = await ForwardAsync("100.100.0.7", "203.0.113.5, 100.100.0.103", _privateRanges, 3);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.5"));
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-2")]
    public async Task OldLimit2_ColdStartWithAnExtraPlatformHop_EndsInsidePrivateSpace_TheDefectThatWasSeen()
    {
        var context = await ForwardAsync("100.100.0.7", "203.0.113.5, 100.100.0.9, 100.100.0.103", _privateRanges, 2);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("100.100.0.9"), "two entries are read and both are platform addresses");
    }

    [Theory]
    [InlineData("198.51.100.200, 10.1.1.1, 203.0.113.77")]
    [InlineData("10.0.0.66, 172.16.0.5, 203.0.113.77")]
    [InlineData("198.51.100.200, 203.0.113.77, 100.100.0.103")]
    [InlineData("10.0.0.66, 10.0.0.67, 203.0.113.77, 100.100.0.9, 100.100.0.103")]
    [Trait("AC", "FEAT-019/US-2")]
    public async Task HostedLimit3_SpoofedEntriesToTheLeftOfTheFirstPublicAddress_AreNeverRead(string forwardedFor)
    {
        var context = await ForwardAsync("100.100.0.7", forwardedFor, _privateRanges, 3);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.77"), "the first public address from the right is the one the platform wrote");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-2")]
    public async Task HostedLimit3_DirectRequestFromAPublicPeer_WithASpoofedHeader_KeepsTheConnectingAddress()
    {
        var context = await ForwardAsync("203.0.113.50", "198.51.100.1, 100.100.0.9, 100.100.0.103", _privateRanges, 3);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.50"));
    }

    [Theory]
    [InlineData("0.0.0.0/0")]
    [InlineData("::/0")]
    [Trait("AC", "FEAT-018/US-3/S6")]
    public void TrustAll_IsRefused_NamingTheKey_NotTheValue(string network)
    {
        var exception = Should.Throw<GatewayConfigurationException>(() => ForwardedHeadersSetup.Configure(new ForwardedHeadersOptions(), [], ["10.0.0.0/8", network], 1));

        exception.Message.ShouldContain("ForwardedHeaders:KnownIPNetworks");
        exception.Message.ShouldNotContain(network);
        exception.Message.ShouldNotContain("10.0.0.0");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(-1)]
    [Trait("AC", "FEAT-018/US-3/S6")]
    public void Limit_OutsideOneToThree_IsRefused_NamingTheKey(int limit)
    {
        var exception = Should.Throw<GatewayConfigurationException>(() => ForwardedHeadersSetup.Configure(new ForwardedHeadersOptions(), [], [], limit));

        exception.Message.ShouldContain("ForwardedHeaders:ForwardLimit");
        exception.Message.ShouldNotContain(limit.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [Trait("AC", "FEAT-018/US-3/S6")]
    public void Limit_OneToThree_IsApplied(int limit)
    {
        var options = new ForwardedHeadersOptions();

        ForwardedHeadersSetup.Configure(options, [], _privateRanges, limit);

        options.ForwardLimit.ShouldBe(limit);
        options.KnownIPNetworks.Count.ShouldBe(_privateRanges.Length);
    }

    [Theory]
    [InlineData("0.0.0.0/1")]
    [InlineData("128.0.0.0/1")]
    [InlineData("::/1")]
    [InlineData("8000::/1")]
    [InlineData("8.8.8.0/24")]
    [InlineData("10.0.0.0/7")]
    [InlineData("172.0.0.0/8")]
    [InlineData("100.0.0.0/8")]
    [Trait("AC", "FEAT-018/US-3/S6")]
    public void NetworkOutsideThePrivateSpace_OrTooWide_IsRefused_NamingTheKey_NotTheValue(string network)
    {
        var exception = Should.Throw<GatewayConfigurationException>(() => ForwardedHeadersSetup.Configure(new ForwardedHeadersOptions(), [], [network], 1));

        exception.Message.ShouldContain("ForwardedHeaders:KnownIPNetworks");
        exception.Message.ShouldNotContain(network);
    }

    [Theory]
    [InlineData("10.0.0.0/8")]
    [InlineData("10.1.2.0/24")]
    [InlineData("172.16.0.0/12")]
    [InlineData("192.168.0.0/16")]
    [InlineData("100.64.0.0/10")]
    [InlineData("fc00::/7")]
    [InlineData("fd12:3456::/32")]
    [InlineData("127.0.0.0/8")]
    [InlineData("::1/128")]
    [Trait("AC", "FEAT-018/US-3/S6")]
    public void NetworkInsideThePrivateSpace_IsAccepted(string network)
    {
        var options = new ForwardedHeadersOptions();

        ForwardedHeadersSetup.Configure(options, [], [network], 1);

        options.KnownIPNetworks.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-3/S6")]
    public void Configuration_ReadsTheLimit_DefaultsToOne_AndRefusesJunkNamingTheKey()
    {
        ForwardedHeadersSetup.ReadForwardLimit(Configuration()).ShouldBe(1);
        ForwardedHeadersSetup.ReadForwardLimit(Configuration(("ForwardedHeaders:ForwardLimit", "2"))).ShouldBe(2);

        var exception = Should.Throw<GatewayConfigurationException>(() => ForwardedHeadersSetup.ReadForwardLimit(Configuration(("ForwardedHeaders:ForwardLimit", "two"))));
        exception.Message.ShouldContain("ForwardedHeaders:ForwardLimit");
        exception.Message.ShouldNotContain("two");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-3/S6")]
    public void AddForwardedHeaders_RefusesAnUnsafeSettingAtRegistration_AndAppliesAGoodOne()
    {
        var bad = Configuration(("ForwardedHeaders:KnownIPNetworks:0", "0.0.0.0/0"));
        Should.Throw<GatewayConfigurationException>(() => new ServiceCollection().AddGatewayForwardedHeaders(bad));

        var good = Configuration(("ForwardedHeaders:KnownIPNetworks:0", "10.0.0.0/8"), ("ForwardedHeaders:ForwardLimit", "2"));
        using var provider = new ServiceCollection().AddGatewayForwardedHeaders(good).BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;

        options.ForwardLimit.ShouldBe(2);
        options.KnownIPNetworks.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-3/S2")]
    public void LogTrustedSummary_WritesCountsAndTheLimit_NoAddress()
    {
        var logger = new CapturingLogger();

        ForwardedHeadersSetup.LogTrustedSummary(logger, Configuration(
            ("ForwardedHeaders:KnownIPNetworks:0", "10.0.0.0/8"),
            ("ForwardedHeaders:KnownIPNetworks:1", "172.16.0.0/12"),
            ("ForwardedHeaders:ForwardLimit", "2")));

        logger.Lines.ShouldBe(["Forwarded headers: trusted proxy networks: 2, forward limit: 2."]);
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            logLevel.ShouldBe(LogLevel.Information);
            Lines.Add(formatter(state, exception));
        }
    }
}
