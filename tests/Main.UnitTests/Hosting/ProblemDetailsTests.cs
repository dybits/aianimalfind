using System.Diagnostics;
using Main.Api.Hosting;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Main.UnitTests.Hosting;

public sealed class ProblemDetailsTests
{
    private static ProblemDetailsContext CreateContext(string traceIdentifier, int status = StatusCodes.Status404NotFound)
    {
        var httpContext = new DefaultHttpContext { TraceIdentifier = traceIdentifier };
        return new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails { Status = status, Title = "t" },
        };
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Errors")]
    public void Customize_AddsTheTraceIdentifierOrTheActivityId()
    {
        Activity.Current = null;
        var plain = CreateContext("trace-123");
        ProblemDetailsSetup.Customize(plain);
        plain.ProblemDetails.Extensions["traceId"].ShouldBe("trace-123");

        using var activity = new Activity("test").Start();
        var withActivity = CreateContext("trace-123");
        ProblemDetailsSetup.Customize(withActivity);
        withActivity.ProblemDetails.Extensions["traceId"].ShouldBe(activity.Id);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-8/S3")]
    [InlineData(413, "The request body is larger than the allowed limit.")]
    [InlineData(415, "The request content type must be multipart/form-data.")]
    public void Customize_BodyTooLargeOrWrongContentType_GetsAShortDetail(int status, string detail)
    {
        var context = CreateContext("trace-1", status);

        ProblemDetailsSetup.Customize(context);

        context.ProblemDetails.Detail.ShouldBe(detail);
    }

    [Fact]
    public void Customize_OtherStatusOrExistingDetail_IsLeftAlone()
    {
        var notFound = CreateContext("trace-1");
        ProblemDetailsSetup.Customize(notFound);
        notFound.ProblemDetails.Detail.ShouldBeNull();

        var withDetail = CreateContext("trace-2", 413);
        withDetail.ProblemDetails.Detail = "custom";
        ProblemDetailsSetup.Customize(withDetail);
        withDetail.ProblemDetails.Detail.ShouldBe("custom");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Errors")]
    public void AddMainProblemDetails_TurnsOnBindingFailuresAsExceptionsAndWiresTheHook()
    {
        var services = new ServiceCollection();
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
        services.AddMainProblemDetails();
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IOptions<RouteHandlerOptions>>().Value.ThrowOnBadRequest.ShouldBeTrue();
        provider.GetRequiredService<IOptions<ProblemDetailsOptions>>().Value.CustomizeProblemDetails.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Errors")]
    public async Task ProblemDetailsService_WritingAnError_ProducesProblemJsonWithTraceIdAndNoInternals()
    {
        await using var provider = ApiServices.Build();
        var httpContext = ApiServices.Context(provider, "trace-789");
        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;

        var written = await provider.GetRequiredService<IProblemDetailsService>().TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = { Status = StatusCodes.Status500InternalServerError },
        });

        written.ShouldBeTrue();
        using var body = (await ApiServices.BodyAsync(httpContext)).ShouldNotBeNull();
        body.RootElement.GetProperty("status").GetInt32().ShouldBe(500);
        body.RootElement.GetProperty("traceId").GetString().ShouldNotBeNullOrEmpty();
        body.RootElement.TryGetProperty("detail", out _).ShouldBeFalse();
        body.RootElement.TryGetProperty("exception", out _).ShouldBeFalse();
        body.RootElement.TryGetProperty("stackTrace", out _).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Errors")]
    public async Task TraceIdFilter_AddsTheTraceIdToProblemsValidationProblemsAndNestedProblems()
    {
        var filter = new ProblemTraceIdFilter();
        var httpContext = new DefaultHttpContext { TraceIdentifier = "trace-f" };
        Activity.Current = null;

        async Task<object?> Run(object? result) =>
            await filter.InvokeAsync(new DefaultEndpointFilterInvocationContext(httpContext), _ => ValueTask.FromResult(result));

        var problem = TypedResults.Problem(statusCode: 404);
        var validation = TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["a"] = ["a.b"] });
        var nested = MainProblems.TooManyRequests("daily-listing-limit", TimeSpan.FromSeconds(5));
        await Run(problem);
        await Run(validation);
        await Run(nested);

        problem.ProblemDetails.Extensions["traceId"].ShouldBe("trace-f");
        validation.ProblemDetails.Extensions["traceId"].ShouldBe("trace-f");
        nested.Problem.ProblemDetails.Extensions["traceId"].ShouldBe("trace-f");
        (await Run(TypedResults.Ok("x"))).ShouldBeOfType<Ok<string>>();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S7")]
    public async Task ProblemWithRetryAfter_Executed_WritesTheHeaderInWholeSecondsAndTheProblem()
    {
        await using var provider = ApiServices.Build();
        var httpContext = ApiServices.Context(provider);
        var result = MainProblems.TooManyRequests("daily-listing-limit", TimeSpan.FromSeconds(41.2));

        await result.ExecuteAsync(httpContext);

        httpContext.Response.StatusCode.ShouldBe(429);
        httpContext.Response.Headers.RetryAfter.ToString().ShouldBe("42");
        using var body = (await ApiServices.BodyAsync(httpContext)).ShouldNotBeNull();
        body.RootElement.GetProperty("type").GetString().ShouldBe("https://aianimalfind.dev/problems/daily-listing-limit");
        result.RetryAfterSeconds.ShouldBe(42);
    }

    [Fact]
    public void ProblemWithRetryAfter_NeverSaysZero()
    {
        MainProblems.TooManyRequests("x", TimeSpan.Zero).RetryAfterSeconds.ShouldBe(1);
        MainProblems.Unavailable("x").RetryAfterSeconds.ShouldBe(30);
    }
}
