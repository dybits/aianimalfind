using System.Globalization;
using System.Text.Json;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Observability;
using AiAnalysis.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AiAnalysis.Infrastructure.Claude;

/// <summary>The settings of the model calls (<c>Ai:Claude</c> section). No secret: the key is <see cref="AiAnalysis.Application.AnthropicKeyOptions"/>.</summary>
public sealed class ClaudeOptions
{
    public const string SectionName = "Ai:Claude";

    /// <summary>The model id (the human's choice, FEAT-007 clarifications).</summary>
    public string Model { get; set; } = "claude-haiku-5-5";

    /// <summary>The most tokens one answer may have.</summary>
    public int MaxTokens { get; set; } = 2048;

    /// <summary>The time one HTTP call may take.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>The prices used for the cost estimate (US dollars per million tokens).</summary>
    public ClaudePricing Pricing { get; set; } = new();
}

/// <summary>Model prices in US dollars per million tokens, and the cache multipliers.</summary>
public sealed class ClaudePricing
{
    public decimal InputPerMillionTokens { get; set; } = 0.10m;

    public decimal OutputPerMillionTokens { get; set; } = 0.50m;

    /// <summary>A cache read costs this fraction of the input price.</summary>
    public decimal CacheReadMultiplier { get; set; } = 0.1m;

    /// <summary>A cache write costs this multiple of the input price.</summary>
    public decimal CacheWriteMultiplier { get; set; } = 1.25m;

    /// <summary>The estimated cost in millionths of a US dollar (one million tokens at $1 cost one million micro-dollars, so tokens times the price per million is already micro-dollars).</summary>
    public long CostMicroUsd(int input, int output, int cacheRead, int cacheWrite) =>
        (long)Math.Round(
            (input * InputPerMillionTokens)
            + (output * OutputPerMillionTokens)
            + (cacheRead * InputPerMillionTokens * CacheReadMultiplier)
            + (cacheWrite * InputPerMillionTokens * CacheWriteMultiplier),
            MidpointRounding.AwayFromZero);
}

/// <summary>Validates <see cref="ClaudeOptions"/> at start-up.</summary>
public sealed class ClaudeOptionsValidator : IValidateOptions<ClaudeOptions>
{
    public ValidateOptionsResult Validate(string? name, ClaudeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(options.Model))
        {
            failures.Add("Ai:Claude:Model is required.");
        }

        if (options.MaxTokens is < 256 or > 8192)
        {
            failures.Add("Ai:Claude:MaxTokens must be between 256 and 8192.");
        }

        if (options.Timeout < TimeSpan.FromSeconds(5) || options.Timeout > TimeSpan.FromMinutes(2))
        {
            failures.Add("Ai:Claude:Timeout must be between 5 seconds and 2 minutes.");
        }

        if (options.Pricing.InputPerMillionTokens < 0 || options.Pricing.OutputPerMillionTokens < 0)
        {
            failures.Add("Ai:Claude:Pricing values must not be negative.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}

/// <summary>One request to the provider, free of SDK types.</summary>
/// <param name="Model">The model id.</param>
/// <param name="MaxTokens">The token limit of the answer.</param>
/// <param name="SystemPrompt">The frozen system prompt (cached).</param>
/// <param name="Schema">The JSON schema of the answer.</param>
/// <param name="Jpeg">The photo.</param>
/// <param name="KnownTraitsJson">For an incremental step: the known traits as JSON.</param>
internal sealed record ClaudeRequest(string Model, int MaxTokens, string SystemPrompt, JsonElement Schema, ReadOnlyMemory<byte> Jpeg, string? KnownTraitsJson);

/// <summary>The single call to the provider. The SDK lives behind this seam, so the retry policy and the mapping are unit-tested without it.</summary>
internal interface IClaudeCaller
{
    /// <exception cref="ClaudeCallException">The provider answered with an error, or the call timed out or could not connect.</exception>
    Task<ClaudeRawResponse> CallAsync(ClaudeRequest request, CancellationToken cancellationToken);
}

/// <summary>A failed provider call, reduced to what the retry policy needs. Carries no response body or message.</summary>
internal sealed class ClaudeCallException : Exception
{
    public ClaudeCallException(int? statusCode, TimeSpan? retryAfter, ProviderErrorInfo? error = null)
        : base("The model call failed.")
    {
        StatusCode = statusCode;
        RetryAfter = retryAfter;
        Error = error;
    }

    public ClaudeCallException()
        : this((int?)null, (TimeSpan?)null)
    {
    }

    public ClaudeCallException(string message)
        : base(message)
    {
    }

    public ClaudeCallException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>The HTTP status; <see langword="null"/> for a timeout or a connection failure.</summary>
    public int? StatusCode { get; }

    /// <summary>The wait the provider asked for (<c>retry-after</c>).</summary>
    public TimeSpan? RetryAfter { get; }

    /// <summary>The provider's error type, message and request id (no personal data), when the error body could be read.</summary>
    public ProviderErrorInfo? Error { get; }
}

/// <summary>The diagnostic part of an Anthropic error body: <c>error.type</c>, <c>error.message</c> and the top-level <c>request_id</c>. Never the request.</summary>
internal sealed record ProviderErrorInfo(string Type, string Message, string RequestId)
{
    private const int MaxLength = 500;

    /// <summary>Reads an error body (<c>{"type":"error","error":{"type":...,"message":...},"request_id":...}</c>); returns <see langword="null"/> when it is not that shape.</summary>
    public static ProviderErrorInfo? Parse(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return new ProviderErrorInfo(
                Clean(error, "type"),
                Clean(error, "message"),
                Clean(root, "request_id"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Clean(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return "unknown";
        }

        var text = new string([.. (value.GetString() ?? string.Empty).Select(character => char.IsControl(character) ? ' ' : character)]).Trim();
        return text.Length == 0 ? "unknown" : text.Length <= MaxLength ? text : text[..MaxLength];
    }
}

/// <summary>
/// The adapter behind <see cref="ITraitExtractor"/> (ADR-0017): builds the request, calls the provider through <see cref="IClaudeCaller"/>
/// with its own retry policy (the SDK's retries are off), and maps the answer. Retries: 429, 5xx and timeouts, three times after 2, 8 and
/// 30 seconds plus jitter (a longer <c>retry-after</c> wins); a cut-off answer is asked for once more; every request sent is reported in <see cref="ExtractionResult.Calls"/> so the caps count the retries too; 401 and 403 mean the key is invalid;
/// any other 4xx and an invalid answer are not retried. Logs carry codes only, never the photo, the traits or the model's text.
/// </summary>
internal sealed class ClaudeTraitExtractor(
    IClaudeCaller caller,
    IOptions<ClaudeOptions> options,
    TimeProvider time,
    ILogger<ClaudeTraitExtractor> logger,
    Func<double>? jitter = null) : ITraitExtractor
{
    internal static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(30)];

    private static readonly TimeSpan _maxRetryAfter = TimeSpan.FromSeconds(60);

    private readonly Func<double> _jitter = jitter ?? (() => Random.Shared.NextDouble());

    public string PromptVersion => ClaudePrompts.PromptVersion;

    public string ModelId => options.Value.Model;

    public async Task<ExtractionResult> ExtractAsync(ExtractionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = options.Value;
        var incremental = request.Mode == StepMode.Incremental;
        var raw = new ClaudeRequest(
            settings.Model,
            settings.MaxTokens,
            ClaudePrompts.SystemPromptV1,
            incremental ? ClaudePrompts.IncrementalSchema : ClaudePrompts.FullSchema,
            request.Jpeg,
            incremental ? KnownTraitsJson.Build(request.Known ?? MergedTraits.Empty) : null);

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
                var usage = UsageOf(response, settings.Pricing);
                billed = Add(billed, usage);
                var mapped = ClaudeResponseMapper.Map(request.Mode, response);

                switch (mapped.Kind)
                {
                    case MappingKind.Ok:
                        return ExtractionResult.Succeeded(mapped.Output!, billed, attempts);
                    case MappingKind.Refused:
                        AiLog.ModelDeclined(logger, response.RefusalCategory ?? "unknown");
                        return ExtractionResult.Declined(billed, attempts);
                    case MappingKind.Truncated when !truncatedRetried:
                        truncatedRetried = true;
                        continue;
                    default:
                        return ExtractionResult.Failed(ExtractionStatus.PermanentFailure, attempts);
                }
            }
            catch (ClaudeCallException exception)
            {
                if (exception.StatusCode is 401 or 403)
                {
                    return ExtractionResult.Failed(ExtractionStatus.KeyInvalid, attempts);
                }

                if (!IsRetryable(exception.StatusCode))
                {
                    if (exception.StatusCode is { } rejected)
                    {
                        AiLog.ProviderRejected(logger, rejected, exception.Error?.Type ?? "unknown", exception.Error?.RequestId ?? "unknown", exception.Error?.Message ?? "unknown");
                    }

                    return ExtractionResult.Failed(ExtractionStatus.PermanentFailure, attempts);
                }

                if (retries >= RetryDelays.Length)
                {
                    return ExtractionResult.Failed(ExtractionStatus.TransientFailure, attempts);
                }

                var delay = DelayFor(retries, exception.RetryAfter);
                AiLog.ProviderRetry(logger, exception.StatusCode is { } code ? code.ToString(CultureInfo.InvariantCulture) : "timeout", retries + 1, (long)delay.TotalMilliseconds);
                retries++;
                await Task.Delay(delay, time, cancellationToken);
            }
        }
    }

    internal TimeSpan DelayFor(int retryIndex, TimeSpan? retryAfter)
    {
        var baseDelay = RetryDelays[retryIndex];
        var jittered = TimeSpan.FromMilliseconds(baseDelay.TotalMilliseconds * (1 + (0.25 * ((2 * _jitter()) - 1))));
        if (retryAfter is { } asked && asked > jittered)
        {
            return asked > _maxRetryAfter ? _maxRetryAfter : asked;
        }

        return jittered;
    }

    private static bool IsRetryable(int? statusCode) => statusCode is null or 408 or 409 or 429 or >= 500;

    private static StepUsage UsageOf(ClaudeRawResponse response, ClaudePricing pricing) => new(
        response.InputTokens,
        response.OutputTokens,
        response.CacheReadTokens,
        response.CacheWriteTokens,
        pricing.CostMicroUsd(response.InputTokens, response.OutputTokens, response.CacheReadTokens, response.CacheWriteTokens));

    private static StepUsage Add(StepUsage left, StepUsage right) => new(
        left.InputTokens + right.InputTokens,
        left.OutputTokens + right.OutputTokens,
        left.CacheReadTokens + right.CacheReadTokens,
        left.CacheWriteTokens + right.CacheWriteTokens,
        left.CostMicroUsd + right.CostMicroUsd);
}

/// <summary>Renders the merged traits as the compact JSON the model gets as "known traits so far" (data, not instructions).</summary>
internal static class KnownTraitsJson
{
    public static string Build(MergedTraits traits)
    {
        ArgumentNullException.ThrowIfNull(traits);

        var known = new
        {
            species = traits.Species is null ? null : new { value = traits.Species.Value.ToString().ToLowerInvariant(), confidence = traits.Species.Confidence },
            breedGuess = traits.BreedGuess is null ? null : new { value = traits.BreedGuess.Value, confidence = traits.BreedGuess.Confidence },
            colours = traits.PrimaryColours.Select(colour => new { value = colour.Value, confidence = colour.Confidence }).ToArray(),
            size = traits.Size is null ? null : new { value = traits.Size.Value.ToString().ToLowerInvariant(), confidence = traits.Size.Confidence },
            markings = traits.Markings is null ? null : new { value = traits.Markings.Value, confidence = traits.Markings.Confidence },
            collar = traits.Collar is null ? null : new { value = traits.Collar.Value == CollarState.Yes ? "yes" : "no", description = traits.CollarDescription, confidence = traits.Collar.Confidence },
            description = traits.Description,
        };

        return JsonSerializer.Serialize(known);
    }
}
