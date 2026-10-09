using System.Net;
using System.Threading.RateLimiting;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Http;

namespace Auth.UnitTests.Hosting;

/// <summary>The <c>google</c> rate-limit policy: 20 per minute, partitioned by client IP only.</summary>
public sealed class GoogleRateLimitTests
{
    private static DefaultHttpContext ContextFor(string? ip)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = ip is null ? null : IPAddress.Parse(ip);
        return context;
    }

    private static int PermittedBeforeRejection(RateLimitPartition<string> partition, int attempts)
    {
        using var limiter = partition.Factory(partition.PartitionKey);
        var permitted = 0;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            using var lease = limiter.AttemptAcquire();
            if (lease.IsAcquired)
            {
                permitted++;
            }
        }

        return permitted;
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S9")]
    public void Google_TwentyPerMinutePerIp_TwentyFirstIsRejected()
    {
        PermittedBeforeRejection(RateLimitPolicies.CreateGoogle(ContextFor("203.0.113.1"), new RateLimitingOptions()), 25).ShouldBe(20);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S9")]
    public void Google_PartitionIsTheClientIpOnly_AnotherIpHasItsOwnBudget()
    {
        var options = new RateLimitingOptions();

        var first = RateLimitPolicies.CreateGoogle(ContextFor("203.0.113.1"), options);
        var second = RateLimitPolicies.CreateGoogle(ContextFor("203.0.113.2"), options);

        first.PartitionKey.ShouldBe("203.0.113.1");
        second.PartitionKey.ShouldBe("203.0.113.2");
        PermittedBeforeRejection(first, 25).ShouldBe(20);
        PermittedBeforeRejection(second, 25).ShouldBe(20);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S9")]
    public void Google_TheBodyOrTheTokenNeverInfluencesThePartition()
    {
        var options = new RateLimitingOptions();
        var one = ContextFor("203.0.113.1");
        one.Request.QueryString = new QueryString("?idToken=aaa");
        var two = ContextFor("203.0.113.1");
        two.Request.Headers["X-Token"] = "bbb";

        RateLimitPolicies.CreateGoogle(two, options).PartitionKey.ShouldBe(RateLimitPolicies.CreateGoogle(one, options).PartitionKey);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S9")]
    public void Options_Default_IsTwentyPerMinuteInSixSegments()
    {
        var rule = new RateLimitingOptions().Google;

        (rule.PermitLimit, rule.Window, rule.Segments).ShouldBe((20, TimeSpan.FromMinutes(1), 6));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S9")]
    public void RuleFor_GooglePolicy_SelectsTheGoogleRule()
    {
        var options = new RateLimitingOptions
        {
            Google = new RateLimitRule { PermitLimit = 3, Window = TimeSpan.FromMinutes(2), Segments = 4 },
        };

        RateLimitPolicies.RuleFor(RateLimitPolicies.Google, options).ShouldBeSameAs(options.Google);
        RateLimitPolicies.Google.ShouldBe("google");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S9")]
    public void Create_ConfiguredGoogleLimit_IsHonoured()
    {
        var options = new RateLimitingOptions
        {
            Google = new RateLimitRule { PermitLimit = 2, Window = TimeSpan.FromMinutes(1), Segments = 2 },
        };

        PermittedBeforeRejection(RateLimitPolicies.CreateGoogle(ContextFor("203.0.113.1"), options), 5).ShouldBe(2);
    }
}
