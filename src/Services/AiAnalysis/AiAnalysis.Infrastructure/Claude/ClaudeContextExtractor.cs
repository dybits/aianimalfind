using System.Globalization;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Observability;
using AiAnalysis.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AiAnalysis.Infrastructure.Claude;

/// <summary>
/// The adapter behind <see cref="IAuthorContextExtractor"/> (ADR-0026): a text-only request (no image block, no prompt caching) built from the
/// cleaned author text, with the retry policy of ADR-0017 (<see cref="ClaudeRetry"/>): 429, 5xx and timeouts three times after 2, 8 and 30 seconds
/// plus jitter; a cut-off answer once more; 401 and 403 mean the key is invalid; any other 4xx and an invalid answer are not retried. Every request
/// sent is counted in <see cref="ContextExtractionResult.Calls"/>. Logs carry codes only: never the text, the facts, and (decision D5) not even
/// the provider's error message, because a 400 could echo the request.
/// </summary>
internal sealed class ClaudeContextExtractor(
    IClaudeCaller caller,
    IOptions<ClaudeOptions> options,
    TimeProvider time,
    ILogger<ClaudeContextExtractor> logger,
    Func<double>? jitter = null) : IAuthorContextExtractor
{
    /// <summary>Logged instead of the provider's error message.</summary>
    internal const string MessageNotLogged = "(message not logged for the context step)";

    private readonly Func<double> _jitter = jitter ?? (() => Random.Shared.NextDouble());

    public string PromptVersion => ClaudeContextPrompts.PromptVersion;

    public string ModelId => options.Value.Model;

    internal TimeSpan DelayFor(int retryIndex, TimeSpan? retryAfter) => ClaudeRetry.DelayFor(retryIndex, retryAfter, _jitter);

    public async Task<ContextExtractionResult> ExtractAsync(ContextExtractionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = options.Value;
        var raw = new ClaudeRequest(
            settings.Model,
            settings.MaxTokens,
            ClaudeContextPrompts.SystemPrompt,
            ClaudeContextPrompts.Schema,
            ReadOnlyMemory<byte>.Empty,
            null,
            UserText: ClaudeContextPrompts.BuildUserText(request.Species, request.Text),
            CacheSystemPrompt: false);

        var retries = 0;
        var truncatedRetried = false;
        var billed = default(StepUsage);
        var attempts = 0;

        while (true)
        {
            try
            {
                attempts++;
                var response = await caller.CallAsync(raw, cancellationToken);
                billed = ClaudeRetry.Add(billed, ClaudeRetry.UsageOf(response, settings.Pricing));
                var mapped = ClaudeContextMapper.Map(response);

                switch (mapped.Kind)
                {
                    case MappingKind.Ok when mapped.Outcome == ContextOutcome.Facts:
                        return ContextExtractionResult.WithFacts(mapped.Facts!, billed, mapped.InstructionsDetected, mapped.Scrubbed, attempts);
                    case MappingKind.Ok:
                        return ContextExtractionResult.NoFacts(billed, mapped.InstructionsDetected, mapped.Scrubbed, attempts);
                    case MappingKind.Refused:
                        AiLog.ModelDeclined(logger, response.RefusalCategory ?? "unknown");
                        return ContextExtractionResult.Declined(billed, attempts);
                    case MappingKind.Truncated when !truncatedRetried:
                        truncatedRetried = true;
                        continue;
                    default:
                        return ContextExtractionResult.Failed(ExtractionStatus.PermanentFailure, attempts);
                }
            }
            catch (ClaudeCallException exception)
            {
                if (exception.StatusCode is 401 or 403)
                {
                    return ContextExtractionResult.Failed(ExtractionStatus.KeyInvalid, attempts);
                }

                if (!ClaudeRetry.IsRetryable(exception.StatusCode))
                {
                    if (exception.StatusCode is { } rejected)
                    {
                        // The error type and request id help support; the message is not logged here, because a provider 400 could echo the request text (D5).
                        AiLog.ProviderRejected(logger, rejected, exception.Error?.Type ?? "unknown", exception.Error?.RequestId ?? "unknown", MessageNotLogged);
                    }

                    return ContextExtractionResult.Failed(ExtractionStatus.PermanentFailure, attempts);
                }

                if (retries >= ClaudeRetry.RetryDelays.Length)
                {
                    return ContextExtractionResult.Failed(ExtractionStatus.TransientFailure, attempts);
                }

                var delay = DelayFor(retries, exception.RetryAfter);
                AiLog.ProviderRetry(logger, exception.StatusCode is { } code ? code.ToString(CultureInfo.InvariantCulture) : "timeout", retries + 1, (long)delay.TotalMilliseconds);
                retries++;
                await Task.Delay(delay, time, cancellationToken);
            }
        }
    }
}
