using System.Text.Json;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.UnitTests.Hosting;

public sealed class ProblemTraceIdFilterTests
{
    private static async Task<object?> RunAsync(object? handlerResult, string traceId = "trace-1")
    {
        var context = new DefaultHttpContext { TraceIdentifier = traceId };
        var filter = new ProblemTraceIdFilter();

        return await filter.InvokeAsync(
            new DefaultEndpointFilterInvocationContext(context),
            _ => ValueTask.FromResult(handlerResult));
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task Invoke_ProblemResult_GetsTheTraceId()
    {
        var result = await RunAsync(Problems.InvalidCredentials());

        result.ShouldBeOfType<ProblemHttpResult>().ProblemDetails.Extensions["traceId"].ShouldBe("trace-1");
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public async Task Invoke_ValidationProblem_GetsTheTraceId()
    {
        var result = await RunAsync(TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["bad"] }));

        result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Extensions["traceId"].ShouldBe("trace-1");
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task Invoke_ProblemInsideATypedResultsUnion_GetsTheTraceId()
    {
        Results<Ok, ProblemHttpResult> union = Problems.EmailTaken();

        await RunAsync(union);

        union.Result.ShouldBeOfType<ProblemHttpResult>().ProblemDetails.Extensions["traceId"].ShouldBe("trace-1");
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task Invoke_NonProblemResult_IsPassedThroughUntouched()
    {
        var ok = TypedResults.Ok("fine");

        (await RunAsync(ok)).ShouldBeSameAs(ok);
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task ProblemResult_Executed_WritesProblemJsonWithTheTraceId()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthProblemDetails();
        await using var provider = services.BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = provider, TraceIdentifier = "trace-9" };
        context.Response.Body = new MemoryStream();
        var problem = Problems.InvalidCredentials();
        await new ProblemTraceIdFilter().InvokeAsync(new DefaultEndpointFilterInvocationContext(context), _ => ValueTask.FromResult<object?>(problem));

        await problem.ExecuteAsync(context);

        context.Response.StatusCode.ShouldBe(401);
        context.Response.ContentType.ShouldNotBeNull().ShouldStartWith("application/problem+json");
        context.Response.Body.Position = 0;
        using var body = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        body.RootElement.GetProperty("detail").GetString().ShouldBe("Invalid email or password.");
        body.RootElement.GetProperty("title").GetString().ShouldBe("Unauthorized");
        body.RootElement.GetProperty("traceId").GetString().ShouldBe("trace-9");
    }
}
