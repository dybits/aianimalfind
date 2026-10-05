using System.Text.Json;
using System.Threading.RateLimiting;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.UnitTests.Hosting;

public sealed class RateLimitRejectionWriterTests
{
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

    private static async Task<(DefaultHttpContext Context, JsonDocument? Body)> RejectAsync(TimeSpan? retryAfter, string? policyName = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthProblemDetails();
        await using var provider = services.BuildServiceProvider();

        var context = new DefaultHttpContext { RequestServices = provider, TraceIdentifier = "trace-429" };
        context.Request.Headers.Accept = "application/json";
        context.Response.Body = new MemoryStream();
        if (policyName is not null)
        {
            context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(new EnableRateLimitingAttribute(policyName)), "test"));
        }

        await RateLimitRejectionWriter.WriteAsync(
            new OnRejectedContext { HttpContext = context, Lease = new FakeLease(retryAfter) },
            TestContext.Current.CancellationToken);

        context.Response.Body.Position = 0;
        var body = context.Response.Body.Length == 0 ? null : await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        return (context, body);
    }

    [Fact]
    [Trait("AC", "US-4/S6")]
    public async Task WriteAsync_LeaseWithRetryAfter_Returns429WithRetryAfterSecondsRoundedUp()
    {
        var (context, _) = await RejectAsync(TimeSpan.FromSeconds(41.2));

        context.Response.StatusCode.ShouldBe(429);
        context.Response.Headers.RetryAfter.ToString().ShouldBe("42");
    }

    [Fact]
    [Trait("AC", "US-4/S6")]
    public async Task WriteAsync_Rejected_WritesProblemDetailsWithTraceId()
    {
        var (context, body) = await RejectAsync(TimeSpan.FromSeconds(30));

        context.Response.ContentType.ShouldNotBeNull().ShouldStartWith("application/problem+json");
        var root = body.ShouldNotBeNull().RootElement;
        root.GetProperty("status").GetInt32().ShouldBe(429);
        root.GetProperty("title").GetString().ShouldBe("Too Many Requests");
        root.GetProperty("detail").GetString().ShouldBe("Too many requests. Try again later.");
        root.GetProperty("traceId").GetString().ShouldNotBeNullOrEmpty();
    }

    [Theory]
    [InlineData("login", 10)]
    [InlineData("register", 600)]
    [InlineData("refresh", 10)]
    [Trait("AC", "US-6/S4")]
    public async Task WriteAsync_LeaseWithoutRetryAfter_FallsBackToOneWindowSegmentOfThePolicy(string policy, int expectedSeconds)
    {
        var (context, _) = await RejectAsync(retryAfter: null, policyName: policy);

        context.Response.Headers.RetryAfter.ToString().ShouldBe(expectedSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
