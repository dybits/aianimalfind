using System.Net;
using System.Threading.RateLimiting;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Hosting;

public sealed class RateLimitPoliciesTests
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
    [Trait("AC", "US-4/S6")]
    public void Register_TenPerHourPerIp_EleventhIsRejected()
    {
        var options = new RateLimitingOptions();
        var partition = RateLimitPolicies.CreateRegister(ContextFor("203.0.113.1"), options);

        using var limiter = partition.Factory(partition.PartitionKey);
        var results = Enumerable.Range(0, 11).Select(_ =>
        {
            using var lease = limiter.AttemptAcquire();
            return lease.IsAcquired;
        }).ToList();

        results.Take(10).ShouldAllBe(acquired => acquired);
        results[10].ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-4/S6")]
    public void Register_AnotherIp_HasItsOwnBudget()
    {
        var options = new RateLimitingOptions();

        PermittedBeforeRejection(RateLimitPolicies.CreateRegister(ContextFor("203.0.113.1"), options), 15).ShouldBe(10);
        PermittedBeforeRejection(RateLimitPolicies.CreateRegister(ContextFor("203.0.113.2"), options), 15).ShouldBe(10);
    }

    [Fact]
    [Trait("AC", "US-6/S4")]
    public void Login_TwentyPerMinutePerIp_TwentyFirstIsRejected()
    {
        PermittedBeforeRejection(RateLimitPolicies.CreateLogin(ContextFor("203.0.113.1"), new RateLimitingOptions()), 25).ShouldBe(20);
    }

    [Fact]
    [Trait("AC", "US-8/S1")]
    public void Refresh_ThirtyPerMinutePerIp_ThirtyFirstIsRejected()
    {
        PermittedBeforeRejection(RateLimitPolicies.CreateRefresh(ContextFor("203.0.113.1"), new RateLimitingOptions()), 35).ShouldBe(30);
    }

    [Fact]
    [Trait("AC", "US-6/S5")]
    public void Login_DifferentEmailsFromOneIp_ShareOnePartitionBecauseOnlyTheIpCounts()
    {
        var options = new RateLimitingOptions();
        var first = ContextFor("203.0.113.1");
        first.Request.QueryString = new QueryString("?email=first@example.com");
        var second = ContextFor("203.0.113.1");
        second.Request.QueryString = new QueryString("?email=second@example.com");
        second.Request.Headers["X-Email"] = "other@example.com";

        var firstPartition = RateLimitPolicies.CreateLogin(first, options);
        var secondPartition = RateLimitPolicies.CreateLogin(second, options);

        secondPartition.PartitionKey.ShouldBe(firstPartition.PartitionKey);
        firstPartition.PartitionKey.ShouldBe("203.0.113.1");
    }

    [Fact]
    [Trait("AC", "US-6/S4")]
    public void PartitionKey_Ipv4MappedIpv6Address_EqualsTheIpv4Key()
    {
        var options = new RateLimitingOptions();
        var mapped = IPAddress.Parse("203.0.113.1").MapToIPv6();
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = mapped;

        RateLimitPolicies.CreateLogin(context, options).PartitionKey.ShouldBe("203.0.113.1");
    }

    [Fact]
    [Trait("AC", "US-6/S4")]
    public void PartitionKey_NoRemoteAddress_IsUnknown()
    {
        RateLimitPolicies.CreateLogin(ContextFor(null), new RateLimitingOptions()).PartitionKey.ShouldBe("unknown");
    }

    [Fact]
    [Trait("AC", "US-6/S4")]
    public void Create_ConfiguredLimit_IsHonoured()
    {
        var options = new RateLimitingOptions
        {
            Login = new RateLimitRule { PermitLimit = 2, Window = TimeSpan.FromMinutes(1), Segments = 2 },
        };

        PermittedBeforeRejection(RateLimitPolicies.CreateLogin(ContextFor("203.0.113.1"), options), 5).ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "US-6/S4")]
    public void Options_Defaults_MatchTheDocumentedLimits()
    {
        var options = new RateLimitingOptions();

        (options.Register.PermitLimit, options.Register.Window).ShouldBe((10, TimeSpan.FromHours(1)));
        (options.Login.PermitLimit, options.Login.Window).ShouldBe((20, TimeSpan.FromMinutes(1)));
        (options.Refresh.PermitLimit, options.Refresh.Window).ShouldBe((30, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    [Trait("AC", "US-6/S4")]
    public void RuleFor_PolicyName_SelectsTheMatchingRule()
    {
        var options = new RateLimitingOptions();

        RateLimitPolicies.RuleFor(RateLimitPolicies.Register, options).ShouldBeSameAs(options.Register);
        RateLimitPolicies.RuleFor(RateLimitPolicies.Login, options).ShouldBeSameAs(options.Login);
        RateLimitPolicies.RuleFor(RateLimitPolicies.Refresh, options).ShouldBeSameAs(options.Refresh);
    }

    [Theory]
    [InlineData("RateLimiting:Login:PermitLimit", "0")]
    [InlineData("RateLimiting:Register:Window", "00:00:00")]
    [InlineData("RateLimiting:Refresh:Segments", "0")]
    [Trait("AC", "US-6/S4")]
    public void StartupValidation_InvalidRule_Fails(string key, string value)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = value }).Build();
        var services = new ServiceCollection();
        services.AddAuthRateLimiting(configuration);
        using var provider = services.BuildServiceProvider();

        Should.Throw<OptionsValidationException>(provider.GetRequiredService<IStartupValidator>().Validate);
    }

    [Fact]
    [Trait("AC", "US-6/S4")]
    public void StartupValidation_DefaultSettings_Pass()
    {
        var services = new ServiceCollection();
        services.AddAuthRateLimiting(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        Should.NotThrow(provider.GetRequiredService<IStartupValidator>().Validate);
    }
}
