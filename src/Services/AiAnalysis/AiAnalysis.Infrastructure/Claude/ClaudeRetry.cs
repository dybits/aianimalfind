using AiAnalysis.Domain;

namespace AiAnalysis.Infrastructure.Claude;

/// <summary>The retry policy of ADR-0017, shared by the photo extractor and the context extractor (D7): the waits, the retryable statuses and the usage arithmetic.</summary>
internal static class ClaudeRetry
{
    /// <summary>The waits before the first, second and third retry.</summary>
    internal static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(30)];

    private static readonly TimeSpan _maxRetryAfter = TimeSpan.FromSeconds(60);

    /// <summary>The wait before retry number <paramref name="retryIndex"/>: the base delay with up to 25 percent jitter, or the provider's <c>retry-after</c> when it is longer (at most 60 s).</summary>
    internal static TimeSpan DelayFor(int retryIndex, TimeSpan? retryAfter, Func<double> jitter)
    {
        var baseDelay = RetryDelays[retryIndex];
        var jittered = TimeSpan.FromMilliseconds(baseDelay.TotalMilliseconds * (1 + (0.25 * ((2 * jitter()) - 1))));
        if (retryAfter is { } asked && asked > jittered)
        {
            return asked > _maxRetryAfter ? _maxRetryAfter : asked;
        }

        return jittered;
    }

    /// <summary>Timeouts and connection failures (no status), 408, 409, 429 and 5xx are retried; any other status is not.</summary>
    internal static bool IsRetryable(int? statusCode) => statusCode is null or 408 or 409 or 429 or >= 500;

    internal static StepUsage UsageOf(ClaudeRawResponse response, ClaudePricing pricing) => new(
        response.InputTokens,
        response.OutputTokens,
        response.CacheReadTokens,
        response.CacheWriteTokens,
        pricing.CostMicroUsd(response.InputTokens, response.OutputTokens, response.CacheReadTokens, response.CacheWriteTokens));

    internal static StepUsage Add(StepUsage left, StepUsage right) => new(
        left.InputTokens + right.InputTokens,
        left.OutputTokens + right.OutputTokens,
        left.CacheReadTokens + right.CacheReadTokens,
        left.CacheWriteTokens + right.CacheWriteTokens,
        left.CostMicroUsd + right.CostMicroUsd);
}
