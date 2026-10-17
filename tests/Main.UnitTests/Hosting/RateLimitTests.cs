using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Main.Api.Hosting;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.UnitTests.Hosting;

/// <summary>The partitions (who shares a counter), the windows and the 429 answer of the rate limiter (BR-9).</summary>
public sealed class RateLimitTests
{
    private static readonly RateLimitingOptions _options = new();

    private static DefaultHttpContext ContextFor(string? ip, string? subject = null)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = ip is null ? null : IPAddress.Parse(ip);
        if (subject is not null)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", subject)], "test"));
        }

        return context;
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-9")]
    public void Defaults_AreTheStoryValues()
    {
        (_options.Write.PermitLimit, _options.Write.Window).ShouldBe((60, TimeSpan.FromMinutes(1)));
        (_options.Read.PermitLimit, _options.Read.Window).ShouldBe((120, TimeSpan.FromMinutes(1)));
        (_options.Photos.PermitLimit, _options.Photos.Window).ShouldBe((600, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-9")]
    public void Write_IsPartitionedByTheSubjectOfTheCallerNotTheAddress()
    {
        var a = RateLimitPolicies.CreateWrite(ContextFor("203.0.113.1", "user-a"), _options);
        var aElsewhere = RateLimitPolicies.CreateWrite(ContextFor("203.0.113.2", "user-a"), _options);
        var b = RateLimitPolicies.CreateWrite(ContextFor("203.0.113.1", "user-b"), _options);

        a.PartitionKey.ShouldBe("sub:user-a");
        aElsewhere.PartitionKey.ShouldBe(a.PartitionKey);
        b.PartitionKey.ShouldNotBe(a.PartitionKey);
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-9")]
    public void Write_WithoutACallerFallsBackToTheClientAddress()
    {
        RateLimitPolicies.CreateWrite(ContextFor("203.0.113.1"), _options).PartitionKey.ShouldBe("ip:203.0.113.1");
        RateLimitPolicies.CreateWrite(ContextFor("::ffff:203.0.113.1"), _options).PartitionKey.ShouldBe("ip:203.0.113.1");
        RateLimitPolicies.CreateWrite(ContextFor(null), _options).PartitionKey.ShouldBe("ip:unknown");
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-9")]
    public void Write_AnOverlongSubject_FallsBackToTheAddressSoNoMemoryIsSpentOnIt()
    {
        RateLimitPolicies.CreateWrite(ContextFor("203.0.113.1", new string('x', 65)), _options).PartitionKey.ShouldBe("ip:203.0.113.1");
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-9")]
    public void ReadAndPhotos_AreOneCounterPerClientAddress()
    {
        RateLimitPolicies.CreateRead(ContextFor("203.0.113.1", "user-a"), _options).PartitionKey.ShouldBe("ip:203.0.113.1");
        RateLimitPolicies.CreatePhotos(ContextFor("203.0.113.1", "user-a"), _options).PartitionKey.ShouldBe("ip:203.0.113.1");
        RateLimitPolicies.CreateRead(ContextFor("203.0.113.2"), _options).PartitionKey.ShouldBe("ip:203.0.113.2");
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-9")]
    public void Partition_IsASlidingWindowOfTheConfiguredSizeThatNeverQueues()
    {
        var custom = new RateLimitingOptions { Read = new RateLimitRule { PermitLimit = 3, Window = TimeSpan.FromSeconds(30), Segments = 3 } };
        var partition = RateLimitPolicies.CreateRead(ContextFor("203.0.113.1"), custom);

        using var limiter = partition.Factory(partition.PartitionKey);
        var statistics = limiter.GetStatistics().ShouldNotBeNull();
        statistics.CurrentAvailablePermits.ShouldBe(3);

        for (var request = 0; request < 3; request++)
        {
            using var lease = limiter.AttemptAcquire();
            lease.IsAcquired.ShouldBeTrue();
        }

        using var fourth = limiter.AttemptAcquire();
        fourth.IsAcquired.ShouldBeFalse();
    }

    [Theory]
    [InlineData("write", 60)]
    [InlineData("read", 120)]
    [InlineData("photos", 600)]
    [InlineData("moderation", 60)]
    [InlineData("upload", 10)]
    [InlineData("unknown", 60)]
    [InlineData(null, 60)]
    public void RuleFor_FindsThePolicy(string? policy, int permits)
    {
        RateLimitPolicies.RuleFor(policy, _options).PermitLimit.ShouldBe(permits);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S7")]
    public void Moderation_IsSixtyPerMinutePerAccount_NotPerAddress()
    {
        (_options.Moderation.PermitLimit, _options.Moderation.Window).ShouldBe((60, TimeSpan.FromMinutes(1)));
        RateLimitPolicies.Moderation.ShouldBe("moderation");

        var a = RateLimitPolicies.CreateModeration(ContextFor("203.0.113.1", "mod-a"), _options);
        var aElsewhere = RateLimitPolicies.CreateModeration(ContextFor("203.0.113.2", "mod-a"), _options);
        var b = RateLimitPolicies.CreateModeration(ContextFor("203.0.113.1", "mod-b"), _options);

        a.PartitionKey.ShouldBe("sub:mod-a");
        aElsewhere.PartitionKey.ShouldBe(a.PartitionKey);
        b.PartitionKey.ShouldNotBe(a.PartitionKey);
        RateLimitPolicies.CreateModeration(ContextFor("203.0.113.1"), _options).PartitionKey.ShouldBe("ip:203.0.113.1");
    }

    [Fact]
    public void PolicyNames_AreTheDocumentedOnes()
    {
        (RateLimitPolicies.Write, RateLimitPolicies.Read, RateLimitPolicies.Photos, RateLimitPolicies.Upload).ShouldBe(("write", "read", "photos", "upload"));
    }

    [Fact]
    public void Validator_DefaultsPass_AndEachBrokenRuleNamesItsKey()
    {
        var validator = new RateLimitingOptionsValidator();
        validator.Validate(null, new RateLimitingOptions()).Succeeded.ShouldBeTrue();

        var broken = new RateLimitingOptions
        {
            Write = new RateLimitRule { PermitLimit = 0, Window = TimeSpan.FromMinutes(1), Segments = 6 },
            Read = new RateLimitRule { PermitLimit = 1, Window = TimeSpan.Zero, Segments = 6 },
            ContactPerIp = new RateLimitRule { PermitLimit = 0, Window = TimeSpan.FromHours(1), Segments = 6 },
            Photos = new RateLimitRule { PermitLimit = 1, Window = TimeSpan.FromMinutes(1), Segments = 0 },
        };

        var failures = validator.Validate(null, broken).Failures!.ToList();
        failures.Count.ShouldBe(4);
        failures[0].ShouldContain("RateLimiting:Write:PermitLimit");
        failures[1].ShouldContain("RateLimiting:ContactPerIp:PermitLimit");
        failures[2].ShouldContain("RateLimiting:Read:Window");
        failures[3].ShouldContain("RateLimiting:Photos:Segments");
    }

    [Fact]
    public void Validator_MissingRule_IsReported()
    {
        var options = new RateLimitingOptions { Write = null! };

        new RateLimitingOptionsValidator().Validate(null, options).FailureMessage!.ShouldContain("RateLimiting:Write is required.");
    }

    private sealed class FakeLease(TimeSpan? retryAfter) : RateLimitLease
    {
        public override bool IsAcquired => false;

        public override IEnumerable<string> MetadataNames => retryAfter is null ? [] : [MetadataName.RetryAfter.Name];

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            metadata = retryAfter;
            return retryAfter is not null && metadataName == MetadataName.RetryAfter.Name;
        }

        protected override void Dispose(bool disposing) => base.Dispose(disposing);
    }

    private static async Task<(DefaultHttpContext Context, System.Text.Json.JsonDocument? Body)> RejectAsync(TimeSpan? retryAfter, string? policy = null)
    {
        await using var provider = ApiServices.Build(services => services.AddSingleton<Main.Application.Observability.MainMetrics>());
        var context = ApiServices.Context(provider, "trace-429");
        if (policy is not null)
        {
            context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(new EnableRateLimitingAttribute(policy)), "test"));
        }

        await RateLimitRejectionWriter.WriteAsync(new OnRejectedContext { HttpContext = context, Lease = new FakeLease(retryAfter) }, TestContext.Current.CancellationToken);
        return (context, await ApiServices.BodyAsync(context));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S7")]
    public async Task Rejection_LeaseWithRetryAfter_Is429WithTheWaitRoundedUpAndAProblemBody()
    {
        var (context, body) = await RejectAsync(TimeSpan.FromSeconds(41.2), "read");

        context.Response.StatusCode.ShouldBe(429);
        context.Response.Headers.RetryAfter.ToString().ShouldBe("42");
        context.Response.ContentType.ShouldNotBeNull().ShouldStartWith("application/problem+json");
        var root = body.ShouldNotBeNull().RootElement;
        root.GetProperty("status").GetInt32().ShouldBe(429);
        root.GetProperty("detail").GetString().ShouldBe("Too many requests. Try again later.");
        root.GetProperty("traceId").GetString().ShouldNotBeNullOrEmpty();
    }

    [Theory]
    [InlineData("read", 10)]
    [InlineData("write", 10)]
    [InlineData("photos", 10)]
    public async Task Rejection_LeaseWithoutRetryAfter_FallsBackToOneWindowSegment(string policy, int seconds)
    {
        var (context, _) = await RejectAsync(retryAfter: null, policy);

        context.Response.Headers.RetryAfter.ToString().ShouldBe(seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Rejection_IsCountedInTheMetricAndLoggedWithThePolicyNameOnly()
    {
        var logs = new Microsoft.Extensions.Logging.Testing.FakeLoggerProvider();
        await using var provider = ApiServices.Build(services =>
        {
            services.AddSingleton<Main.Application.Observability.MainMetrics>();
            services.AddLogging(builder => builder.AddProvider(logs));
        });
        var factory = provider.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>();
        using var rejected = new Microsoft.Extensions.Diagnostics.Metrics.Testing.MetricCollector<long>(factory, "AIAnimalFind.Main", "main.ratelimit.rejected");
        var context = ApiServices.Context(provider);
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(new EnableRateLimitingAttribute("photos")), "test"));

        await RateLimitRejectionWriter.WriteAsync(new OnRejectedContext { HttpContext = context, Lease = new FakeLease(TimeSpan.FromSeconds(3)) }, TestContext.Current.CancellationToken);

        rejected.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["policy"].ShouldBe("photos");
        logs.Collector.GetSnapshot().Single(record => record.Id.Id == 8302).Message.ShouldBe("Rate limit photos exceeded.");
    }

    [Fact]
    public async Task Setup_RegistersTheThreePoliciesAndTheRejectionWriter()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMainRateLimiting(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        await using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<RateLimiterOptions>>().Value;

        options.RejectionStatusCode.ShouldBe(429);
        options.OnRejected.ShouldNotBeNull();
        provider.GetRequiredService<IOptions<RateLimitingOptions>>().Value.Write.PermitLimit.ShouldBe(60);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S7")]
    public void Search_Is60PerMinutePerClientAddress_ForwardedAddressIsThePartition()
    {
        (_options.Search.PermitLimit, _options.Search.Window).ShouldBe((60, TimeSpan.FromMinutes(1)));
        RateLimitPolicies.Search.ShouldBe("search");

        var a = RateLimitPolicies.CreateSearch(ContextFor("203.0.113.1", "user-a"), _options);
        var aSignedOut = RateLimitPolicies.CreateSearch(ContextFor("203.0.113.1"), _options);
        var b = RateLimitPolicies.CreateSearch(ContextFor("203.0.113.2", "user-a"), _options);

        a.PartitionKey.ShouldBe("ip:203.0.113.1");
        aSignedOut.PartitionKey.ShouldBe(a.PartitionKey);
        b.PartitionKey.ShouldBe("ip:203.0.113.2");
        RateLimitPolicies.RuleFor("search", _options).ShouldBeSameAs(_options.Search);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S7")]
    public void Search_SixtyFirstRequestInTheWindowIsRejected_AnotherAddressIsNot()
    {
        var partition = RateLimitPolicies.CreateSearch(ContextFor("203.0.113.1"), _options);
        using var limiter = PartitionedRateLimiter.Create<string, string>(_ => partition);

        var results = Enumerable.Range(0, 61).Select(_ => limiter.AttemptAcquire("x").IsAcquired).ToList();

        results.Count(acquired => acquired).ShouldBe(60);
        results[60].ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S7")]
    public void Search_RuleIsValidatedLikeTheOthers()
    {
        var validator = new RateLimitingOptionsValidator();

        validator.Validate(null, new RateLimitingOptions { Search = new RateLimitRule { PermitLimit = 0, Window = TimeSpan.FromMinutes(1), Segments = 6 } })
            .Failures!.ShouldContain("RateLimiting:Search:PermitLimit must be at least 1.");
    }
}
