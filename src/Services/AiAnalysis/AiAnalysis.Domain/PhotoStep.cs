namespace AiAnalysis.Domain;

/// <summary>
/// The cached result of one Claude call for one photo at one position of the chain (<c>ai.PhotoSteps</c>). The <see cref="ChainKey"/>
/// covers the included photos before it, the prompt version and the model, so a rebuild after a photo was removed reuses every step
/// whose preceding chain did not change.
/// </summary>
public sealed class PhotoStep
{
    // For EF Core.
    private PhotoStep()
    {
        ChainKey = [];
        PromptVersion = string.Empty;
        ModelId = string.Empty;
        ResultJson = string.Empty;
    }

    public PhotoStep(
        Guid photoId,
        byte[] chainKey,
        string promptVersion,
        string modelId,
        StepMode mode,
        StepOutput output,
        string resultJson,
        StepUsage usage,
        DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(chainKey);
        ArgumentNullException.ThrowIfNull(output);

        PhotoId = photoId;
        ChainKey = chainKey;
        PromptVersion = promptVersion;
        ModelId = modelId;
        Mode = mode;
        Outcome = output.Outcome;
        SameAnimal = output.SameAnimal;
        SameAnimalConfidence = output.SameAnimalConfidence;
        ResultJson = resultJson;
        InputTokens = usage.InputTokens;
        OutputTokens = usage.OutputTokens;
        CacheReadTokens = usage.CacheReadTokens;
        CacheWriteTokens = usage.CacheWriteTokens;
        CostMicroUsd = usage.CostMicroUsd;
        CreatedAt = createdAt;
    }

    /// <summary>EF Core generated sequential key (ADR-0003).</summary>
    public Guid Id { get; private set; }

    public Guid PhotoId { get; private set; }

    /// <summary>SHA-256 over the included preceding photos, the prompt version and the model (32 bytes).</summary>
    public byte[] ChainKey { get; private set; }

    public string PromptVersion { get; private set; }

    public string ModelId { get; private set; }

    public StepMode Mode { get; private set; }

    public StepOutcome Outcome { get; private set; }

    public SameAnimalVerdict SameAnimal { get; private set; }

    public double SameAnimalConfidence { get; private set; }

    /// <summary>The validated, clipped <see cref="StepOutput"/> as JSON (at most 4000 characters). An opaque cache value, never queried by field.</summary>
    public string ResultJson { get; private set; }

    public int InputTokens { get; private set; }

    public int OutputTokens { get; private set; }

    public int CacheReadTokens { get; private set; }

    public int CacheWriteTokens { get; private set; }

    /// <summary>The estimated cost in millionths of a US dollar.</summary>
    public long CostMicroUsd { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}

/// <summary>Token counts and the estimated cost of one Claude call.</summary>
/// <param name="InputTokens">Input tokens not served from the cache.</param>
/// <param name="OutputTokens">Output tokens.</param>
/// <param name="CacheReadTokens">Input tokens read from the prompt cache.</param>
/// <param name="CacheWriteTokens">Input tokens written to the prompt cache.</param>
/// <param name="CostMicroUsd">The estimated cost in millionths of a US dollar.</param>
public readonly record struct StepUsage(int InputTokens, int OutputTokens, int CacheReadTokens, int CacheWriteTokens, long CostMicroUsd);
