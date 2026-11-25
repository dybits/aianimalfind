using System.Text.Json;
using Gateway.Api.Hosting;
using Microsoft.AspNetCore.Http;

namespace Gateway.UnitTests;

/// <summary>Rate limiting at the edge: per client IP, per policy, answered by the gateway itself.</summary>
public sealed class GatewayRateLimitingTests
{
    private static readonly Dictionary<string, string?> _tight = new()
    {
        ["RateLimiting:General:PermitLimit"] = "2",
        ["RateLimiting:General:Window"] = "00:01:00",
        ["RateLimiting:General:Segments"] = "6",
        ["RateLimiting:Auth:PermitLimit"] = "1",
        ["RateLimiting:Auth:Window"] = "00:00:30",
        ["RateLimiting:Auth:Segments"] = "3",
    };

    [Fact]
    public async Task Requests_above_the_limit_are_429_and_not_proxied()
    {
        await using var host = GatewayTestHost.Create(_tight);

        (await host.SendAsync("GET", "/api/listings")).Status.ShouldBe(200);
        (await host.SendAsync("GET", "/api/listings")).Status.ShouldBe(200);
        var rejected = await host.SendAsync("GET", "/api/listings");

        rejected.Status.ShouldBe(429);
        rejected.Cluster.ShouldBeNull();
        rejected.Headers["Retry-After"].ShouldBe("10"); // One segment of the one-minute window.
        rejected.Headers["Cache-Control"].ShouldBe("no-store");

        using var problem = JsonDocument.Parse(rejected.Body);
        problem.RootElement.GetProperty("status").GetInt32().ShouldBe(429);
        problem.RootElement.GetProperty("title").GetString().ShouldBe("Too Many Requests");
        problem.RootElement.GetProperty("detail").GetString().ShouldBe("Too many requests. Try again later.");
        problem.RootElement.GetProperty("traceId").GetString().ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Each_client_address_has_its_own_counter()
    {
        await using var host = GatewayTestHost.Create(_tight);

        (await host.SendAsync("POST", "/api/auth/login", remoteIp: "198.51.100.1")).Status.ShouldBe(200);
        (await host.SendAsync("POST", "/api/auth/login", remoteIp: "198.51.100.1")).Status.ShouldBe(429);

        (await host.SendAsync("POST", "/api/auth/login", remoteIp: "198.51.100.2")).Status.ShouldBe(200);
    }

    [Fact]
    public async Task The_auth_and_the_general_policy_do_not_share_a_counter()
    {
        await using var host = GatewayTestHost.Create(_tight);

        (await host.SendAsync("POST", "/api/auth/login")).Status.ShouldBe(200);
        var rejected = await host.SendAsync("POST", "/api/auth/refresh");

        rejected.Status.ShouldBe(429);
        rejected.Headers["Retry-After"].ShouldBe("10"); // 30 seconds in 3 segments.
        (await host.SendAsync("GET", "/api/listings")).Status.ShouldBe(200);
    }

    [Fact]
    public async Task Refused_calls_are_counted_too()
    {
        await using var host = GatewayTestHost.Create(_tight);

        // The limiter runs before authorization: two 401 answers use up the two permits.
        (await host.SendAsync("GET", "/api/my/listings")).Status.ShouldBe(401);
        (await host.SendAsync("GET", "/api/my/listings")).Status.ShouldBe(401);

        (await host.SendAsync("GET", "/api/my/listings", host.Token())).Status.ShouldBe(429);
    }

    [Fact]
    public async Task Health_endpoints_are_not_limited()
    {
        await using var host = GatewayTestHost.Create(_tight);

        for (var i = 0; i < 10; i++)
        {
            (await host.SendAsync("GET", "/alive")).Status.ShouldBe(200);
        }
    }

    [Fact]
    public async Task The_browser_address_forwarded_by_a_loopback_proxy_is_the_client_address()
    {
        await using var host = GatewayTestHost.Create(_tight);

        // Web on the same machine forwards two different browsers: two counters.
        var first = await host.SendAsync("POST", "/api/auth/login", remoteIp: "127.0.0.1", forwardedFor: "203.0.113.7");
        var second = await host.SendAsync("POST", "/api/auth/login", remoteIp: "127.0.0.1", forwardedFor: "203.0.113.8");
        var firstAgain = await host.SendAsync("POST", "/api/auth/login", remoteIp: "127.0.0.1", forwardedFor: "203.0.113.7");

        first.Status.ShouldBe(200);
        first.ClientIp.ShouldBe("203.0.113.7");
        second.Status.ShouldBe(200);
        second.ClientIp.ShouldBe("203.0.113.8");
        firstAgain.Status.ShouldBe(429);
    }

    [Fact]
    public async Task A_forwarded_address_from_an_untrusted_caller_is_ignored()
    {
        await using var host = GatewayTestHost.Create(_tight);

        // A remote caller cannot escape its counter by inventing addresses.
        var first = await host.SendAsync("POST", "/api/auth/login", remoteIp: "198.51.100.50", forwardedFor: "203.0.113.7");
        var second = await host.SendAsync("POST", "/api/auth/login", remoteIp: "198.51.100.50", forwardedFor: "203.0.113.8");

        first.ClientIp.ShouldBe("198.51.100.50");
        second.Status.ShouldBe(429);
    }

    [Fact]
    public async Task Only_the_last_forwarded_address_is_trusted()
    {
        await using var host = GatewayTestHost.Create(_tight);

        // The browser sent its own X-Forwarded-For; the trusted proxy appended the real address.
        var response = await host.SendAsync("GET", "/api/listings", remoteIp: "127.0.0.1", forwardedFor: "10.0.0.1, 203.0.113.9");

        response.ClientIp.ShouldBe("203.0.113.9");
    }

    [Fact]
    public void Client_ip_maps_ipv4_in_ipv6_and_falls_back_to_unknown()
    {
        var mapped = new DefaultHttpContext();
        mapped.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("::ffff:192.0.2.4");
        var none = new DefaultHttpContext();

        GatewayRateLimiting.ClientIp(mapped).ShouldBe("192.0.2.4");
        GatewayRateLimiting.ClientIp(none).ShouldBe("unknown");
        GatewayRateLimiting.PartitionKey(GatewayRateLimiting.Auth, mapped).ShouldBe("gateway-auth:ip:192.0.2.4");
    }

    [Theory]
    [InlineData("00:01:00", 6, 10)]
    [InlineData("00:00:30", 3, 10)]
    [InlineData("00:00:02", 6, 1)]
    [InlineData("01:00:00", 1, 3600)]
    public void Retry_after_is_one_segment_and_at_least_a_second(string window, int segments, int expectedSeconds)
    {
        var rule = new GatewayRateLimitRule { PermitLimit = 1, Window = TimeSpan.Parse(window, System.Globalization.CultureInfo.InvariantCulture), Segments = segments };

        GatewayRateLimiting.RetryAfter(rule).ShouldBe(TimeSpan.FromSeconds(expectedSeconds));
    }

    private static readonly Dictionary<string, string?> _hosted = new(_tight)
    {
        ["ForwardedHeaders:KnownIPNetworks:0"] = "10.0.0.0/8",
        ["ForwardedHeaders:ForwardLimit"] = "2",
    };

    [Fact]
    [Trait("AC", "FEAT-018/US-3/S1")]
    public async Task Hosted_two_browsers_behind_the_web_app_get_two_counters()
    {
        await using var host = GatewayTestHost.Create(_hosted);

        // Web (10.0.0.7) forwards the browser address; the platform ingress (10.0.0.9) appends the Web replica.
        var firstBrowser = await host.SendAsync("POST", "/api/auth/login", remoteIp: "10.0.0.9", forwardedFor: "203.0.113.5, 10.0.0.7");
        var firstAgain = await host.SendAsync("POST", "/api/auth/login", remoteIp: "10.0.0.9", forwardedFor: "203.0.113.5, 10.0.0.7");
        var secondBrowser = await host.SendAsync("POST", "/api/auth/login", remoteIp: "10.0.0.9", forwardedFor: "203.0.113.6, 10.0.0.7");

        firstBrowser.ClientIp.ShouldBe("203.0.113.5");
        firstAgain.Status.ShouldBe(429);
        secondBrowser.ClientIp.ShouldBe("203.0.113.6");
        secondBrowser.Status.ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-3/S5")]
    public async Task Hosted_a_spoofed_header_sent_straight_to_the_external_gateway_does_not_change_the_counter()
    {
        await using var host = GatewayTestHost.Create(_hosted);

        // The ingress appends the real (public) caller; whatever the caller wrote before it is never read.
        var first = await host.SendAsync("POST", "/api/auth/login", remoteIp: "10.0.0.9", forwardedFor: "192.0.2.1, 198.51.100.90");
        var second = await host.SendAsync("POST", "/api/auth/login", remoteIp: "10.0.0.9", forwardedFor: "192.0.2.2, 198.51.100.90");

        first.ClientIp.ShouldBe("198.51.100.90");
        second.Status.ShouldBe(429);
    }
}
