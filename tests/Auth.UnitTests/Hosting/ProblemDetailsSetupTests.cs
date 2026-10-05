using System.Diagnostics;
using System.Text.Json;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Hosting;

public sealed class ProblemDetailsSetupTests
{
    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthProblemDetails();
        return services.BuildServiceProvider();
    }

    private static ProblemDetailsContext CreateContext(string traceIdentifier)
    {
        var httpContext = new DefaultHttpContext { TraceIdentifier = traceIdentifier };
        return new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails { Status = StatusCodes.Status404NotFound, Title = "Not Found" },
        };
    }

    [Fact]
    [Trait("AC", "BR-8")]
    public void Customize_NoActivity_AddsTraceIdentifierAsTraceId()
    {
        Activity.Current = null;
        var context = CreateContext("trace-123");

        ProblemDetailsSetup.Customize(context);

        context.ProblemDetails.Extensions["traceId"].ShouldBe("trace-123");
    }

    [Theory]
    [InlineData(413, "The request body is larger than the allowed limit.")]
    [InlineData(415, "The request content type must be application/json.")]
    [Trait("AC", "US-4/S5")]
    public void Customize_BodyTooLargeOrWrongContentType_GetsAShortDetail(int status, string detail)
    {
        var context = CreateContext("trace-1");
        context.ProblemDetails.Status = status;

        ProblemDetailsSetup.Customize(context);

        context.ProblemDetails.Detail.ShouldBe(detail);
    }

    [Fact]
    [Trait("AC", "BR-8")]
    public void Customize_OtherStatusOrExistingDetail_IsLeftAlone()
    {
        var notFound = CreateContext("trace-1");
        ProblemDetailsSetup.Customize(notFound);
        notFound.ProblemDetails.Detail.ShouldBeNull();

        var withDetail = CreateContext("trace-2");
        withDetail.ProblemDetails.Status = 413;
        withDetail.ProblemDetails.Detail = "custom";
        ProblemDetailsSetup.Customize(withDetail);
        withDetail.ProblemDetails.Detail.ShouldBe("custom");
    }

    [Fact]
    [Trait("AC", "BR-8")]
    public void Customize_ActivityPresent_AddsActivityIdAsTraceId()
    {
        using var activity = new Activity("test").Start();
        var context = CreateContext("trace-123");

        ProblemDetailsSetup.Customize(context);

        context.ProblemDetails.Extensions["traceId"].ShouldBe(activity.Id);
    }

    [Fact]
    [Trait("AC", "BR-8")]
    public void AddAuthProblemDetails_Registered_WiresTheTraceIdHook()
    {
        using var provider = BuildProvider();

        var hook = provider.GetRequiredService<IOptions<ProblemDetailsOptions>>().Value.CustomizeProblemDetails;

        hook.ShouldNotBeNull();
        var context = CreateContext("trace-456");
        Activity.Current = null;
        hook(context);
        context.ProblemDetails.Extensions["traceId"].ShouldBe("trace-456");
    }

    [Fact]
    [Trait("AC", "BR-8")]
    public void AddAuthProblemDetails_Registered_BindingFailuresAreThrownSoTheHandlerCanDescribeThem()
    {
        // Even if the host switched it off, the setup turns it on: BadRequestExceptionHandler writes the problem body.
        var services = new ServiceCollection();
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
        services.AddAuthProblemDetails();
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IOptions<RouteHandlerOptions>>().Value.ThrowOnBadRequest.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "BR-8")]
    public async Task ProblemDetailsService_WritingAnError_ProducesProblemJsonWithTraceIdAndNoInternals()
    {
        using var provider = BuildProvider();
        var httpContext = new DefaultHttpContext { TraceIdentifier = "trace-789", RequestServices = provider };
        httpContext.Request.Headers.Accept = "application/json";
        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        httpContext.Response.Body = new MemoryStream();

        var written = await provider.GetRequiredService<IProblemDetailsService>().TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = { Status = StatusCodes.Status500InternalServerError },
        });

        written.ShouldBeTrue();
        httpContext.Response.Body.Position = 0;
        using var body = await JsonDocument.ParseAsync(httpContext.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        var root = body.RootElement;
        root.GetProperty("status").GetInt32().ShouldBe(500);
        root.GetProperty("traceId").GetString().ShouldNotBeNullOrEmpty();
        root.TryGetProperty("detail", out _).ShouldBeFalse();
        root.TryGetProperty("exception", out _).ShouldBeFalse();
        root.TryGetProperty("stackTrace", out _).ShouldBeFalse();
    }
}
