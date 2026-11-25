using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;
using Yarp.ReverseProxy.Forwarder;

namespace Gateway.Api.Hosting;

/// <summary>
/// Resilience of the calls from the gateway to a service (<c>Resilience</c> section). Every service (cluster) has its own pipeline:
/// <list type="bullet">
/// <item><b>Retry</b>: a request that can safely be repeated (GET or HEAD without a body) is sent again when no connection could be
/// made. A request that changes something is never repeated: the service may already have done the work.</item>
/// <item><b>Circuit breaker</b>: when too many calls to one service fail at the transport level, the gateway stops calling it for a
/// while and answers 503 at once, instead of letting every caller wait for the same failure.</item>
/// <item><b>Timeout</b>: a repeatable request waits a bounded time for the answer to begin.</item>
/// </list>
/// An answer of a service, whatever its status, is never a failure here: a 503 a service sends on purpose passes through unchanged.
/// </summary>
internal sealed class GatewayResilienceOptions
{
    public const string SectionName = "Resilience";

    /// <summary>How many times a repeatable request is sent again after a failed connection (0 turns the retry off).</summary>
    public int RetryAttempts { get; set; } = 2;

    /// <summary>The wait before the first repeat; it doubles for the next one and is jittered.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>How long one attempt of a repeatable request may wait for the answer to begin (110 s: a cold start of the service plus the serverless database can take about 100 s, ADR-0031; it stays below the 115 s activity timeout of the cluster and the 120 s of Web).</summary>
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(110);

    /// <summary>The share of failed calls, within <see cref="BreakerSamplingDuration"/>, that opens the circuit.</summary>
    public double BreakerFailureRatio { get; set; } = 0.5;

    /// <summary>The circuit never opens on fewer calls than this within the sampling time.</summary>
    public int BreakerMinimumThroughput { get; set; } = 6;

    /// <summary>The time over which the failures are counted.</summary>
    public TimeSpan BreakerSamplingDuration { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>How long the circuit stays open before one trial call is let through.</summary>
    public TimeSpan BreakDuration { get; set; } = TimeSpan.FromSeconds(15);
}

/// <summary>Validates <see cref="GatewayResilienceOptions"/>. The messages name the key only, never a value.</summary>
internal sealed class GatewayResilienceOptionsValidator : IValidateOptions<GatewayResilienceOptions>
{
    public ValidateOptionsResult Validate(string? name, GatewayResilienceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        const string Section = GatewayResilienceOptions.SectionName;

        if (options.RetryAttempts is < 0 or > 5)
        {
            failures.Add($"{Section}:RetryAttempts must be between 0 and 5.");
        }

        if (options.RetryDelay < TimeSpan.Zero || options.RetryDelay > TimeSpan.FromSeconds(10))
        {
            failures.Add($"{Section}:RetryDelay must be between 0 and 10 seconds.");
        }

        if (options.AttemptTimeout < TimeSpan.FromSeconds(1) || options.AttemptTimeout > TimeSpan.FromMinutes(5))
        {
            failures.Add($"{Section}:AttemptTimeout must be between 1 second and 5 minutes.");
        }

        if (options.BreakerFailureRatio is not (> 0 and <= 1))
        {
            failures.Add($"{Section}:BreakerFailureRatio must be above 0 and at most 1.");
        }

        if (options.BreakerMinimumThroughput is < 2 or > 10_000)
        {
            failures.Add($"{Section}:BreakerMinimumThroughput must be between 2 and 10000.");
        }

        if (options.BreakerSamplingDuration < TimeSpan.FromSeconds(1) || options.BreakerSamplingDuration > TimeSpan.FromMinutes(10))
        {
            failures.Add($"{Section}:BreakerSamplingDuration must be between 1 second and 10 minutes.");
        }

        if (options.BreakDuration < TimeSpan.FromSeconds(1) || options.BreakDuration > TimeSpan.FromMinutes(10))
        {
            failures.Add($"{Section}:BreakDuration must be between 1 second and 10 minutes.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}

/// <summary>The two pipelines of one service. They share one circuit breaker, so every call to the service is counted once.</summary>
/// <param name="Repeatable">Retry, then the circuit breaker, then the attempt timeout.</param>
/// <param name="Single">The circuit breaker only: one attempt, no timeout of its own (the proxy has an inactivity timeout).</param>
internal sealed record ClusterPipelines(ResiliencePipeline<HttpResponseMessage> Repeatable, ResiliencePipeline<HttpResponseMessage> Single)
{
    public static ClusterPipelines Create(GatewayResilienceOptions options, TimeProvider timeProvider, ILogger logger, string cluster)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        var breaker = new ResiliencePipelineBuilder<HttpResponseMessage> { TimeProvider = timeProvider }
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions<HttpResponseMessage>
            {
                // Transport failures only. A caller that goes away (OperationCanceledException) says nothing about the service.
                ShouldHandle = new PredicateBuilder<HttpResponseMessage>().Handle<HttpRequestException>().Handle<TimeoutRejectedException>(),
                FailureRatio = options.BreakerFailureRatio,
                MinimumThroughput = options.BreakerMinimumThroughput,
                SamplingDuration = options.BreakerSamplingDuration,
                BreakDuration = options.BreakDuration,
                OnOpened = _ =>
                {
                    GatewayResilience.LogCircuitOpened(logger, cluster);
                    return ValueTask.CompletedTask;
                },
                OnClosed = _ =>
                {
                    GatewayResilience.LogCircuitClosed(logger, cluster);
                    return ValueTask.CompletedTask;
                },
            })
            .Build();

        var repeatable = new ResiliencePipelineBuilder<HttpResponseMessage> { TimeProvider = timeProvider };
        if (options.RetryAttempts > 0)
        {
            repeatable.AddRetry(new RetryStrategyOptions<HttpResponseMessage>
            {
                // Only "no connection": after a timeout the service may still be working on the request, so that is not repeated.
                ShouldHandle = new PredicateBuilder<HttpResponseMessage>().Handle<HttpRequestException>(),
                MaxRetryAttempts = options.RetryAttempts,
                Delay = options.RetryDelay,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = options.RetryDelay > TimeSpan.Zero,
                OnRetry = arguments =>
                {
                    GatewayResilience.LogRetry(logger, cluster, arguments.AttemptNumber + 1);
                    return ValueTask.CompletedTask;
                },
            });
        }

        repeatable.AddPipeline(breaker).AddTimeout(options.AttemptTimeout);

        return new ClusterPipelines(repeatable.Build(), breaker);
    }
}

/// <summary>Runs every call of the proxy to a service through the pipelines of that service.</summary>
internal sealed class ResilienceHandler(ClusterPipelines pipelines) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var pipeline = IsRepeatable(request) ? pipelines.Repeatable : pipelines.Single;
        return await pipeline.ExecuteAsync(async token => await base.SendAsync(request, token), cancellationToken);
    }

    /// <summary>A request may be sent again only when it reads (GET, HEAD) and carries no body that was already consumed.</summary>
    internal static bool IsRepeatable(HttpRequestMessage request) =>
        request.Content is null && (request.Method == HttpMethod.Get || request.Method == HttpMethod.Head);
}

/// <summary>The HTTP client of the proxy with the resilience handler in front of the handler the proxy would use itself.</summary>
internal sealed class ResilientForwarderHttpClientFactory(
    IOptions<GatewayResilienceOptions> options,
    TimeProvider timeProvider,
    ILoggerFactory loggers) : ForwarderHttpClientFactory
{
    protected override HttpMessageHandler WrapHandler(ForwarderHttpClientContext context, HttpMessageHandler handler)
    {
        ArgumentNullException.ThrowIfNull(context);

        var pipelines = ClusterPipelines.Create(options.Value, timeProvider, loggers.CreateLogger("Gateway.Api.Resilience"), context.ClusterId);
        return new ResilienceHandler(pipelines) { InnerHandler = base.WrapHandler(context, handler) };
    }
}

internal static partial class GatewayResilience
{
    /// <summary>Registers the options and the client factory. Must be called before the reverse proxy is added.</summary>
    public static IServiceCollection AddGatewayResilience(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<GatewayResilienceOptions>()
            .Bind(configuration.GetSection(GatewayResilienceOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<GatewayResilienceOptions>, GatewayResilienceOptionsValidator>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IForwarderHttpClientFactory, ResilientForwarderHttpClientFactory>();

        return services;
    }

    /// <summary>The open-circuit exception among the causes of a proxy failure, if any.</summary>
    internal static BrokenCircuitException? FindBrokenCircuit(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is BrokenCircuitException broken)
            {
                return broken;
            }
        }

        return null;
    }

    /// <summary>True when an attempt ran into the attempt timeout.</summary>
    internal static bool IsAttemptTimeout(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is TimeoutRejectedException)
            {
                return true;
            }
        }

        return false;
    }

    [LoggerMessage(EventId = 9004, Level = LogLevel.Information, Message = "A call to the service {Cluster} found no connection; attempt {Attempt} follows.")]
    internal static partial void LogRetry(ILogger logger, string cluster, int attempt);

    [LoggerMessage(EventId = 9005, Level = LogLevel.Warning, Message = "The circuit of the service {Cluster} is open: its calls fail too often, the gateway answers 503 without calling it.")]
    internal static partial void LogCircuitOpened(ILogger logger, string cluster);

    [LoggerMessage(EventId = 9006, Level = LogLevel.Information, Message = "The circuit of the service {Cluster} is closed again.")]
    internal static partial void LogCircuitClosed(ILogger logger, string cluster);
}
