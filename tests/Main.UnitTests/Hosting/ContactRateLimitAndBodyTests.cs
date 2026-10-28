using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Main.Api.Hosting;
using Main.Application.Results;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;

namespace Main.UnitTests.Hosting;

/// <summary>The contact request limits and problem shapes at the API edge (FEAT-011 T19): 20 attempts an hour per account, the 4 KB body, availableAgainAt.</summary>
public sealed class ContactRateLimitAndBodyTests
{
    private static readonly RateLimitingOptions _options = new();

    private static DefaultHttpContext ContextFor(string? subject)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.1");
        if (subject is not null)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", subject)], "test"));
        }

        return context;
    }

    // ---- rate limit ----

    [Fact]
    [Trait("AC", "FEAT-011/BR-2")]
    public void Contact_IsTwentyAnHourPerAccount_AndEveryAttemptCounts()
    {
        (_options.Contact.PermitLimit, _options.Contact.Window).ShouldBe((20, TimeSpan.FromHours(1)));
        RateLimitPolicies.Contact.ShouldBe("contact");
        RateLimitPolicies.RuleFor("contact", _options).PermitLimit.ShouldBe(20);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-2")]
    public void Contact_IsPartitionedBySubject_NotByAddress_AndFallsBackToTheAddress()
    {
        var a = RateLimitPolicies.CreateContact(ContextFor("user-a"), _options);
        var b = RateLimitPolicies.CreateContact(ContextFor("user-b"), _options);

        a.PartitionKey.ShouldBe("sub:user-a");
        b.PartitionKey.ShouldNotBe(a.PartitionKey);
        RateLimitPolicies.CreateContact(ContextFor(null), _options).PartitionKey.ShouldBe("ip:203.0.113.1");
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-2")]
    public async Task Contact_TheTwentyFirstAttemptInTheHour_IsRefused()
    {
        var partition = RateLimitPolicies.CreateContact(ContextFor("user-a"), _options);
        using var limiter = PartitionedRateLimiter.Create<string, string>(_ => partition);

        for (var attempt = 1; attempt <= 20; attempt++)
        {
            using var lease = await limiter.AcquireAsync("x", 1, TestContext.Current.CancellationToken);
            lease.IsAcquired.ShouldBeTrue($"attempt {attempt}");
        }

        using var refused = await limiter.AcquireAsync("x", 1, TestContext.Current.CancellationToken);
        refused.IsAcquired.ShouldBeFalse();
    }

    [Fact]
    public void TheValidator_CoversTheContactRule()
    {
        var broken = new RateLimitingOptions { Contact = new RateLimitRule { PermitLimit = 0, Window = TimeSpan.FromHours(1), Segments = 6 } };

        new RateLimitingOptionsValidator().Validate(null, broken).Failures!.ShouldHaveSingleItem().ShouldContain("RateLimiting:Contact:PermitLimit");
    }

    // ---- the 4 KB body ----

    private sealed class RefusedLease : RateLimitLease
    {
        public override bool IsAcquired => false;

        public override IEnumerable<string> MetadataNames => [];

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            metadata = null;
            return false;
        }
    }

    private sealed class FakeFeature : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => false;

        public long? MaxRequestBodySize { get; set; } = RequestBodyLimitMiddleware.DefaultMaxBodyBytes;
    }

    private static async Task<(DefaultHttpContext Context, bool NextCalled, FakeFeature Feature)> InvokeAsync(long? contentLength, bool signedIn)
    {
        await using var provider = ApiServices.Build();
        var nextCalled = false;
        var problems = provider.GetRequiredService<IProblemDetailsService>();
        var second = new RequestBodyLimitMiddleware(_ => { nextCalled = true; return Task.CompletedTask; }, problems, raiseLimit: true);
        var first = new RequestBodyLimitMiddleware(second.InvokeAsync, problems, raiseLimit: false);

        var context = ApiServices.Context(provider);
        context.Request.ContentLength = contentLength;
        if (signedIn)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity("test"));
        }

        var feature = new FakeFeature();
        context.Features.Set<IHttpMaxRequestBodySizeFeature>(feature);
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(new UploadBodyLimitMetadata(4096)), "contact"));

        await first.InvokeAsync(context);
        return (context, nextCalled, feature);
    }

    [Theory]
    [Trait("AC", "FEAT-011/NFR-Security")]
    [InlineData(null)]
    [InlineData(4096L)]
    public async Task ASmallBody_WithinFourKilobytes_PassesAndTheKestrelLimitIsLowered(long? contentLength)
    {
        var (context, nextCalled, feature) = await InvokeAsync(contentLength, signedIn: true);

        nextCalled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(200);
        feature.MaxRequestBodySize.ShouldBe(4096, "a body without a Content-Length is cut at 4 KB as well");
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Security")]
    public async Task ABodyAnnouncedAboveFourKilobytes_Is413_AndTheEndpointIsSkipped()
    {
        var (context, nextCalled, _) = await InvokeAsync(4097, signedIn: true);

        nextCalled.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status413PayloadTooLarge);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Security")]
    public async Task TheSmallLimit_AlsoHoldsBeforeTheSignInIsKnown()
    {
        var (_, _, feature) = await InvokeAsync(null, signedIn: false);

        feature.MaxRequestBodySize.ShouldBe(4096);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Security")]
    public async Task The413AndThe429_OfANoStoreEndpoint_AreNoStoreToo()
    {
        await using var provider = ApiServices.Build(services => services.AddSingleton<Main.Application.Observability.MainMetrics>());
        var tooLarge = ApiServices.Context(provider);
        tooLarge.Request.ContentLength = 4097;
        tooLarge.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(new UploadBodyLimitMetadata(4096), new NoStoreMetadata()), "contact"));
        var problems = provider.GetRequiredService<IProblemDetailsService>();
        await new RequestBodyLimitMiddleware(_ => Task.CompletedTask, problems, raiseLimit: false).InvokeAsync(tooLarge);

        var limited = ApiServices.Context(provider);
        limited.SetEndpoint(new Endpoint(
            _ => Task.CompletedTask,
            new EndpointMetadataCollection(new Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute("contact"), new NoStoreMetadata()),
            "contact"));
        await RateLimitRejectionWriter.WriteAsync(new Microsoft.AspNetCore.RateLimiting.OnRejectedContext { HttpContext = limited, Lease = new RefusedLease() }, TestContext.Current.CancellationToken);

        tooLarge.Response.StatusCode.ShouldBe(413);
        limited.Response.StatusCode.ShouldBe(429);
        foreach (var context in new[] { tooLarge, limited })
        {
            context.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
            context.Response.Headers.Pragma.ToString().ShouldBe("no-cache");
        }
    }

    // ---- problems ----

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void AvailableAgainAt_IsIsoUtcRoundedUpToTheSecond()
    {
        MainProblems.FormatUtc(new DateTimeOffset(2026, 10, 29, 14, 30, 0, TimeSpan.Zero)).ShouldBe("2026-10-29T14:30:00Z");
        MainProblems.FormatUtc(new DateTimeOffset(2026, 10, 29, 14, 30, 0, TimeSpan.Zero).AddMilliseconds(1)).ShouldBe("2026-10-29T14:30:01Z");
        MainProblems.FormatUtc(new DateTimeOffset(2026, 10, 29, 16, 30, 0, TimeSpan.FromHours(2))).ShouldBe("2026-10-29T14:30:00Z");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void FromFailure_CarriesAvailableAgainAtOnlyWhenTheResultHasOne()
    {
        var at = new DateTimeOffset(2026, 10, 29, 14, 30, 0, TimeSpan.Zero);

        var with = (ProblemHttpResult)MainProblems.FromFailure(OperationResult<int>.Conflict("contact-cooldown", at));
        var without = (ProblemHttpResult)MainProblems.FromFailure(OperationResult<int>.Conflict("contact-request-open"));
        var limit = (ProblemWithRetryAfter)MainProblems.FromFailure(OperationResult<int>.TooManyRequests("contact-daily-limit", TimeSpan.FromHours(2), at));

        with.ProblemDetails.Extensions["availableAgainAt"].ShouldBe("2026-10-29T14:30:00Z");
        without.ProblemDetails.Extensions.ShouldNotContainKey("availableAgainAt");
        limit.Problem.ProblemDetails.Extensions["availableAgainAt"].ShouldBe("2026-10-29T14:30:00Z");
        limit.RetryAfterSeconds.ShouldBe(7200);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void FromFailure_ANotFoundWithACode_HasTheStableType_AndWithoutOneKeepsTheGenericType()
    {
        var coded = (ProblemHttpResult)MainProblems.FromFailure(OperationResult<int>.NotFound("contact-request-not-found"));
        var plain = (ProblemHttpResult)MainProblems.FromFailure(OperationResult<int>.NotFound());

        coded.StatusCode.ShouldBe(404);
        coded.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/contact-request-not-found");
        plain.ProblemDetails.Type.ShouldBe(MainProblems.NotFoundType);
    }
}
