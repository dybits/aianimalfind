using System.Text.Json;
using Gateway.Api.Hosting;
using Microsoft.AspNetCore.Http;
using Yarp.ReverseProxy.Forwarder;

namespace Gateway.UnitTests;

/// <summary>What a caller sees when the service behind a route cannot be reached.</summary>
public sealed class GatewayProxyErrorTests
{
    [Theory]
    [InlineData(ForwarderError.Request, 502, 502, "Bad Gateway")]
    [InlineData(ForwarderError.RequestTimedOut, 504, 504, "Gateway Timeout")]
    [InlineData(ForwarderError.NoAvailableDestinations, 503, 502, "Bad Gateway")]
    public async Task An_unreachable_service_is_a_problem_without_any_detail(ForwarderError error, int proxyStatus, int expectedStatus, string title)
    {
        await using var host = GatewayTestHost.Create();
        var context = host.NewContext();
        context.Response.StatusCode = proxyStatus;
        context.Features.Set<IForwarderErrorFeature>(new ErrorFeature(error, new HttpRequestException("connection refused (localhost:7101)")));

        await GatewayProblems.WriteProxyErrorAsync(context);

        context.Response.StatusCode.ShouldBe(expectedStatus);
        context.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
        context.Response.Headers.RetryAfter.Count.ShouldBe(0);

        var body = System.Text.Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
        using var problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("status").GetInt32().ShouldBe(expectedStatus);
        problem.RootElement.GetProperty("title").GetString().ShouldBe(title);
        problem.RootElement.GetProperty("type").GetString().ShouldBe("https://aianimalfind.dev/problems/upstream-unavailable");
        problem.RootElement.GetProperty("traceId").GetString().ShouldNotBeNullOrWhiteSpace();

        // Neither the address of the service nor the exception text leaves the gateway.
        body.ShouldNotContain("7101");
        body.ShouldNotContain("refused");
    }

    [Fact]
    public async Task A_forwarded_answer_is_left_alone()
    {
        await using var host = GatewayTestHost.Create();
        var context = host.NewContext();
        context.Response.StatusCode = StatusCodes.Status404NotFound;

        await GatewayProblems.WriteProxyErrorAsync(context);

        context.Response.StatusCode.ShouldBe(404);
        context.Response.Body.Length.ShouldBe(0);
        context.Response.Headers.CacheControl.Count.ShouldBe(0);
    }

    private sealed record ErrorFeature(ForwarderError Error, Exception? Exception) : IForwarderErrorFeature;
}
