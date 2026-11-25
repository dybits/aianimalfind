using System.Net;
using System.Text.Json;
using Gateway.Api.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Polly.CircuitBreaker;
using Polly.Timeout;
using Yarp.ReverseProxy.Forwarder;

namespace Gateway.UnitTests;

/// <summary>Retry, circuit breaker and timeout of the calls from the gateway to a service.</summary>
public sealed class GatewayResilienceTests
{
    private static readonly Uri _address = new("https://service.test/api/listings");

    [Fact]
    public async Task A_read_is_sent_again_when_no_connection_could_be_made()
    {
        var service = new StubService(Refuse, Refuse, _ => Ok());
        using var client = Client(service, Options());

        using var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, _address), CancellationToken.None);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        service.Calls.ShouldBe(3);
    }

    [Fact]
    public async Task A_read_gives_up_after_the_configured_attempts()
    {
        var service = new StubService(Refuse);
        using var client = Client(service, Options(retryAttempts: 2));

        await Should.ThrowAsync<HttpRequestException>(() => client.SendAsync(new HttpRequestMessage(HttpMethod.Get, _address), CancellationToken.None));

        service.Calls.ShouldBe(3); // The first attempt and two repeats.
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task A_request_that_changes_something_is_never_sent_again(string method)
    {
        var service = new StubService(Refuse);
        using var client = Client(service, Options());

        await Should.ThrowAsync<HttpRequestException>(() => client.SendAsync(new HttpRequestMessage(new HttpMethod(method), _address), CancellationToken.None));

        service.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task A_read_with_a_body_is_not_sent_again()
    {
        var service = new StubService(Refuse);
        using var client = Client(service, Options());
        using var request = new HttpRequestMessage(HttpMethod.Get, _address) { Content = new StringContent("x") };

        await Should.ThrowAsync<HttpRequestException>(() => client.SendAsync(request, CancellationToken.None));

        service.Calls.ShouldBe(1);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task An_answer_of_the_service_is_passed_on_whatever_its_status(HttpStatusCode status)
    {
        var service = new StubService(_ => new HttpResponseMessage(status));
        using var client = Client(service, Options(minimumThroughput: 2));

        for (var i = 0; i < 6; i++)
        {
            using var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, _address), CancellationToken.None);
            response.StatusCode.ShouldBe(status);
        }

        // No repeat, and the circuit stays closed: the service is reachable and answers on purpose.
        service.Calls.ShouldBe(6);
    }

    [Fact]
    public async Task The_circuit_opens_after_repeated_failures_and_the_service_is_no_longer_called()
    {
        var time = new FakeTimeProvider();
        var service = new StubService(Refuse);
        using var client = Client(service, Options(retryAttempts: 0, minimumThroughput: 4), time);

        for (var i = 0; i < 4; i++)
        {
            await Should.ThrowAsync<HttpRequestException>(() => client.SendAsync(new HttpRequestMessage(HttpMethod.Post, _address), CancellationToken.None));
        }

        var broken = await Should.ThrowAsync<BrokenCircuitException>(() => client.SendAsync(new HttpRequestMessage(HttpMethod.Post, _address), CancellationToken.None));
        await Should.ThrowAsync<BrokenCircuitException>(() => client.SendAsync(new HttpRequestMessage(HttpMethod.Get, _address), CancellationToken.None));

        service.Calls.ShouldBe(4); // The fifth and the sixth call never left the gateway.
        GatewayResilience.FindBrokenCircuit(new InvalidOperationException("wrapped", broken)).ShouldBeSameAs(broken);
    }

    [Fact]
    public async Task After_the_break_one_trial_call_closes_the_circuit_again()
    {
        var time = new FakeTimeProvider();
        var healthy = false;
        var service = new StubService(token => healthy ? Ok() : Refuse(token));
        using var client = Client(service, Options(retryAttempts: 0, minimumThroughput: 2, breakDuration: TimeSpan.FromSeconds(15)), time);

        for (var i = 0; i < 2; i++)
        {
            await Should.ThrowAsync<HttpRequestException>(() => client.SendAsync(new HttpRequestMessage(HttpMethod.Post, _address), CancellationToken.None));
        }

        await Should.ThrowAsync<BrokenCircuitException>(() => client.SendAsync(new HttpRequestMessage(HttpMethod.Post, _address), CancellationToken.None));

        healthy = true;
        time.Advance(TimeSpan.FromSeconds(14));
        await Should.ThrowAsync<BrokenCircuitException>(() => client.SendAsync(new HttpRequestMessage(HttpMethod.Post, _address), CancellationToken.None));

        time.Advance(TimeSpan.FromSeconds(2));
        using var trial = await client.SendAsync(new HttpRequestMessage(HttpMethod.Post, _address), CancellationToken.None);
        using var next = await client.SendAsync(new HttpRequestMessage(HttpMethod.Post, _address), CancellationToken.None);

        trial.StatusCode.ShouldBe(HttpStatusCode.OK);
        next.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Failures_of_reads_and_writes_are_counted_by_one_circuit()
    {
        var service = new StubService(Refuse);
        using var client = Client(service, Options(retryAttempts: 0, minimumThroughput: 4), new FakeTimeProvider());

        for (var i = 0; i < 2; i++)
        {
            await Should.ThrowAsync<HttpRequestException>(() => client.SendAsync(new HttpRequestMessage(HttpMethod.Get, _address), CancellationToken.None));
            await Should.ThrowAsync<HttpRequestException>(() => client.SendAsync(new HttpRequestMessage(HttpMethod.Post, _address), CancellationToken.None));
        }

        await Should.ThrowAsync<BrokenCircuitException>(() => client.SendAsync(new HttpRequestMessage(HttpMethod.Get, _address), CancellationToken.None));
    }

    [Fact]
    public async Task A_caller_that_goes_away_does_not_count_against_the_service()
    {
        var service = new StubService(GoAway);
        using var client = Client(service, Options(retryAttempts: 0, minimumThroughput: 2), new FakeTimeProvider());

        for (var i = 0; i < 6; i++)
        {
            await Should.ThrowAsync<OperationCanceledException>(() => client.SendAsync(new HttpRequestMessage(HttpMethod.Post, _address), CancellationToken.None));
        }

        service.Calls.ShouldBe(6);
    }

    [Fact]
    public async Task A_read_that_gets_no_answer_in_time_is_a_timeout_and_is_not_repeated()
    {
        var time = new FakeTimeProvider();
        var service = StubService.Async(async token =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Ok();
        });
        using var client = Client(service, Options(attemptTimeout: TimeSpan.FromSeconds(5)), time);

        var call = client.SendAsync(new HttpRequestMessage(HttpMethod.Get, _address), CancellationToken.None);
        await service.Started.Task;
        time.Advance(TimeSpan.FromSeconds(6));

        var exception = await Should.ThrowAsync<TimeoutRejectedException>(() => call);

        service.Calls.ShouldBe(1);
        GatewayResilience.IsAttemptTimeout(new InvalidOperationException("wrapped", exception)).ShouldBeTrue();
        GatewayResilience.IsAttemptTimeout(new HttpRequestException("refused")).ShouldBeFalse();
    }

    [Theory]
    [InlineData("GET", false, true)]
    [InlineData("HEAD", false, true)]
    [InlineData("GET", true, false)]
    [InlineData("POST", false, false)]
    [InlineData("PUT", false, false)]
    [InlineData("DELETE", false, false)]
    [InlineData("PATCH", false, false)]
    public void Only_bodyless_reads_are_repeatable(string method, bool withBody, bool expected)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), _address) { Content = withBody ? new StringContent("x") : null };

        ResilienceHandler.IsRepeatable(request).ShouldBe(expected);
    }

    [Fact]
    public async Task An_open_circuit_is_answered_503_with_retry_after_and_no_detail()
    {
        await using var host = GatewayTestHost.Create();
        var context = host.NewContext();
        context.Response.StatusCode = StatusCodes.Status502BadGateway;
        context.Features.Set<IForwarderErrorFeature>(new ErrorFeature(
            ForwarderError.Request,
            new BrokenCircuitException("The circuit is now open and is not allowing calls.", TimeSpan.FromSeconds(9))));

        await GatewayProblems.WriteProxyErrorAsync(context);

        context.Response.StatusCode.ShouldBe(503);
        context.Response.Headers.RetryAfter.ToString().ShouldBe("9");
        context.Response.Headers.CacheControl.ToString().ShouldBe("no-store");

        var body = System.Text.Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
        using var problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("type").GetString().ShouldBe("https://aianimalfind.dev/problems/upstream-unavailable");
        problem.RootElement.GetProperty("traceId").GetString().ShouldNotBeNullOrWhiteSpace();
        body.ShouldNotContain("circuit");
    }

    [Fact]
    public async Task An_open_circuit_without_a_wait_uses_the_configured_break()
    {
        await using var host = GatewayTestHost.Create(new Dictionary<string, string?> { ["Resilience:BreakDuration"] = "00:00:20" });
        var context = host.NewContext();
        context.Features.Set<IForwarderErrorFeature>(new ErrorFeature(ForwarderError.Request, new BrokenCircuitException("open")));

        await GatewayProblems.WriteProxyErrorAsync(context);

        context.Response.StatusCode.ShouldBe(503);
        context.Response.Headers.RetryAfter.ToString().ShouldBe("20");
    }

    [Fact]
    public async Task An_attempt_timeout_is_answered_504()
    {
        await using var host = GatewayTestHost.Create();
        var context = host.NewContext();
        context.Response.StatusCode = StatusCodes.Status502BadGateway;
        context.Features.Set<IForwarderErrorFeature>(new ErrorFeature(ForwarderError.Request, new TimeoutRejectedException("timeout")));

        await GatewayProblems.WriteProxyErrorAsync(context);

        context.Response.StatusCode.ShouldBe(504);
    }

    [Fact]
    public void Options_validator_names_the_keys_and_no_values()
    {
        var validator = new GatewayResilienceOptionsValidator();

        validator.Validate(null, new GatewayResilienceOptions()).Succeeded.ShouldBeTrue();
        validator.Validate(null, new GatewayResilienceOptions { RetryAttempts = 0, RetryDelay = TimeSpan.Zero }).Succeeded.ShouldBeTrue();

        var result = validator.Validate(null, new GatewayResilienceOptions
        {
            RetryAttempts = 6,
            RetryDelay = TimeSpan.FromSeconds(11),
            AttemptTimeout = TimeSpan.Zero,
            BreakerFailureRatio = 0,
            BreakerMinimumThroughput = 1,
            BreakerSamplingDuration = TimeSpan.Zero,
            BreakDuration = TimeSpan.FromHours(1),
        });

        result.Failures.ShouldBe(
        [
            "Resilience:RetryAttempts must be between 0 and 5.",
            "Resilience:RetryDelay must be between 0 and 10 seconds.",
            "Resilience:AttemptTimeout must be between 1 second and 5 minutes.",
            "Resilience:BreakerFailureRatio must be above 0 and at most 1.",
            "Resilience:BreakerMinimumThroughput must be between 2 and 10000.",
            "Resilience:BreakerSamplingDuration must be between 1 second and 10 minutes.",
            "Resilience:BreakDuration must be between 1 second and 10 minutes.",
        ]);
    }

    [Fact]
    public async Task The_proxy_uses_the_resilient_client_factory()
    {
        await using var host = GatewayTestHost.Create();

        var factory = (IForwarderHttpClientFactory)host.Services.GetService(typeof(IForwarderHttpClientFactory))!;

        factory.ShouldBeOfType<ResilientForwarderHttpClientFactory>();
        Should.NotThrow(() => host.Services.EnsureGatewayConfigurationIsValid());
    }

    private static HttpResponseMessage Ok() => new(HttpStatusCode.OK);

    private static HttpResponseMessage Refuse(CancellationToken token) => throw new HttpRequestException("refused");

    private static HttpResponseMessage GoAway(CancellationToken token) => throw new OperationCanceledException();

    private static GatewayResilienceOptions Options(
        int retryAttempts = 2,
        int minimumThroughput = 100,
        TimeSpan? attemptTimeout = null,
        TimeSpan? breakDuration = null) => new()
        {
            RetryAttempts = retryAttempts,
            RetryDelay = TimeSpan.Zero,
            AttemptTimeout = attemptTimeout ?? TimeSpan.FromSeconds(110),
            BreakerFailureRatio = 0.5,
            BreakerMinimumThroughput = minimumThroughput,
            BreakerSamplingDuration = TimeSpan.FromSeconds(30),
            BreakDuration = breakDuration ?? TimeSpan.FromSeconds(15),
        };

    private static HttpMessageInvoker Client(StubService service, GatewayResilienceOptions options, TimeProvider? time = null)
    {
        var pipelines = ClusterPipelines.Create(options, time ?? TimeProvider.System, NullLogger.Instance, "main");
        return new HttpMessageInvoker(new ResilienceHandler(pipelines) { InnerHandler = service });
    }

    /// <summary>A service that answers each call with the next behaviour (the last one repeats).</summary>
    private sealed class StubService : HttpMessageHandler
    {
        private readonly Func<CancellationToken, Task<HttpResponseMessage>>[] _behaviours;
        private int _calls;

        public StubService(params Func<CancellationToken, HttpResponseMessage>[] behaviours)
        {
            _behaviours = [.. behaviours.Select(behaviour => (Func<CancellationToken, Task<HttpResponseMessage>>)(token =>
            {
                try
                {
                    return Task.FromResult(behaviour(token));
                }
                catch (Exception exception)
                {
                    return Task.FromException<HttpResponseMessage>(exception);
                }
            }))];
        }

        private StubService(Func<CancellationToken, Task<HttpResponseMessage>> behaviour, bool asynchronous)
        {
            _ = asynchronous;
            _behaviours = [behaviour];
        }

        public static StubService Async(Func<CancellationToken, Task<HttpResponseMessage>> behaviour) => new(behaviour, asynchronous: true);

        public int Calls => _calls;

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var index = Interlocked.Increment(ref _calls) - 1;
            Started.TrySetResult();
            return _behaviours[Math.Min(index, _behaviours.Length - 1)](cancellationToken);
        }
    }

    private sealed record ErrorFeature(ForwarderError Error, Exception? Exception) : IForwarderErrorFeature;
}
