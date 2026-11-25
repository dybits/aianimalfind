using System.Net;
using Gateway.Api.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Gateway.UnitTests;

/// <summary>
/// The whole client-IP chain of the hosted environment (FEAT-019 post-merge M4, ADR-0028), hop by hop with the real
/// <see cref="ForwardedHeadersMiddleware"/>: browser, public ingress, Web (<c>ClientIpForwardingHandler</c> sets the header from the connection),
/// internal ingress, gateway (YARP <c>Set</c> = one value from the connection), ingress, Auth/Main. Each ingress appends the downstream address;
/// a request that wakes an app from zero gets one more private platform hop. The walk is the same code in all four apps, so this one model
/// stands for them (their own tests pin the single hop).
/// </summary>
public sealed class ClientIpChainTests
{
    private static readonly string[] _privateRanges = ["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "100.64.0.0/10", "fc00::/7"];
    private const string Browser = "203.0.113.5";

    private static async Task<string> WalkAsync(string peer, string forwardedFor, int limit)
    {
        var options = new ForwardedHeadersOptions();
        ForwardedHeadersSetup.Configure(options, [], _privateRanges, limit);
        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance, Options.Create(options));
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
        context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        await middleware.Invoke(context);
        return context.Connection.RemoteIpAddress!.ToString();
    }

    /// <summary>What an ingress passes on: the header it got plus the downstream address, plus the platform entry when the app was cold.</summary>
    private static string Ingress(string? incoming, string downstream, bool cold) =>
        string.Join(", ", new[] { incoming, downstream, cold ? "100.100.0.103" : null }.Where(part => part is not null));

    /// <summary>Browser to Auth/Main through Web (<paramref name="viaWeb"/>) or straight to the public gateway, with the limits of one deployment.</summary>
    private static async Task<string> ClientIpAtServiceAsync(string? spoofed, bool viaWeb, bool webCold, bool gatewayCold, bool serviceCold, int webLimit, int gatewayLimit, int serviceLimit)
    {
        var atGateway = string.Empty;
        if (viaWeb)
        {
            var atWeb = Ingress(spoofed, Browser, webCold);
            var webSees = await WalkAsync("100.100.0.50", atWeb, webLimit);
            atGateway = Ingress(webSees, "100.100.0.7", gatewayCold);
        }
        else
        {
            atGateway = Ingress(spoofed, Browser, gatewayCold);
        }

        var gatewaySees = await WalkAsync("100.100.0.51", atGateway, gatewayLimit);
        var atService = Ingress(gatewaySees, "100.100.0.8", serviceCold);
        return await WalkAsync("100.100.0.52", atService, serviceLimit);
    }

    public static TheoryData<bool, bool, bool> ColdCombinations() => new()
    {
        { false, false, false }, { true, false, false }, { false, true, false }, { false, false, true }, { true, true, true },
    };

    [Theory]
    [MemberData(nameof(ColdCombinations))]
    [Trait("AC", "FEAT-019/US-2")]
    public async Task HostedLimits_ViaWeb_ServiceSeesTheBrowser_WarmOrCold(bool webCold, bool gatewayCold, bool serviceCold) =>
        (await ClientIpAtServiceAsync(null, viaWeb: true, webCold, gatewayCold, serviceCold, 3, 3, 3)).ShouldBe(Browser);

    [Theory]
    [MemberData(nameof(ColdCombinations))]
    [Trait("AC", "FEAT-019/US-2")]
    public async Task HostedLimits_ViaWeb_ASpoofedHeaderFromTheBrowser_IsIgnored(bool webCold, bool gatewayCold, bool serviceCold) =>
        (await ClientIpAtServiceAsync("198.51.100.9, 10.1.1.1", viaWeb: true, webCold, gatewayCold, serviceCold, 3, 3, 3)).ShouldBe(Browser);

    [Theory]
    [MemberData(nameof(ColdCombinations))]
    [Trait("AC", "FEAT-019/US-2")]
    public async Task HostedLimits_StraightToThePublicGateway_ASpoofedHeaderIsIgnored(bool unused, bool gatewayCold, bool serviceCold)
    {
        _ = unused;
        (await ClientIpAtServiceAsync("198.51.100.9, 10.1.1.1", viaWeb: false, false, gatewayCold, serviceCold, 3, 3, 3)).ShouldBe(Browser);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-2")]
    public async Task PreviousLimits_WarmRequest_WorkedAsDesigned() =>
        (await ClientIpAtServiceAsync(null, viaWeb: true, false, false, false, 1, 2, 2)).ShouldBe(Browser);

    [Fact]
    [Trait("AC", "FEAT-019/US-2")]
    public async Task PreviousLimits_ColdRequest_EndedOnAPlatformAddress_TheDefectThatWasSeen() =>
        (await ClientIpAtServiceAsync(null, viaWeb: true, false, true, true, 1, 2, 2)).ShouldStartWith("100.100.");
}
