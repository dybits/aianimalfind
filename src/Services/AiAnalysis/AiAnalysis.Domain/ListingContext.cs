namespace AiAnalysis.Domain;

/// <summary>
/// The cached result of the context step for one listing (<c>ai.ListingContexts</c>, ADR-0026): the facts the model extracted from the
/// author text, or the reason there are none. One row per listing, replaced in place when the <see cref="ContextKey"/> changes. The key
/// covers the prompt version, the model, the species and the cleaned text, never the photos.
/// </summary>
public sealed class ListingContext
{
    // For EF Core.
    private ListingContext()
    {
        ContextKey = [];
        PromptVersion = string.Empty;
        ModelId = string.Empty;
    }

    public ListingContext(
        Guid listingId,
        byte[] contextKey,
        string promptVersion,
        string modelId,
        ContextOutcome outcome,
        string? authorFacts,
        StepUsage usage,
        DateTimeOffset createdAt)
    {
        ListingId = listingId;
        ContextKey = [];
        PromptVersion = string.Empty;
        ModelId = string.Empty;
        Replace(contextKey, promptVersion, modelId, outcome, authorFacts, usage, createdAt);
    }

    public Guid ListingId { get; private set; }

    /// <summary>SHA-256 of the prompt version, the model, the species and the cleaned text (32 bytes).</summary>
    public byte[] ContextKey { get; private set; }

    public string PromptVersion { get; private set; }

    public string ModelId { get; private set; }

    public ContextOutcome Outcome { get; private set; }

    /// <summary>The extracted facts (at most 400 characters); only for <see cref="ContextOutcome.Facts"/>, otherwise <see langword="null"/>.</summary>
    public string? AuthorFacts { get; private set; }

    public int InputTokens { get; private set; }

    public int OutputTokens { get; private set; }

    public int CacheReadTokens { get; private set; }

    public int CacheWriteTokens { get; private set; }

    /// <summary>The estimated cost in millionths of a US dollar.</summary>
    public long CostMicroUsd { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The facts the embedding text may use: the stored facts for a <see cref="ContextOutcome.Facts"/> row, otherwise nothing.</summary>
    public string? UsableFacts => Outcome == ContextOutcome.Facts ? AuthorFacts : null;

    /// <summary>True when this row answers the given key, prompt and model, so no new call is needed.</summary>
    public bool Matches(byte[] contextKey, string promptVersion, string modelId) =>
        ContextKey.AsSpan().SequenceEqual(contextKey) && PromptVersion == promptVersion && ModelId == modelId;

    /// <summary>Replaces every value. Facts exist only for <see cref="ContextOutcome.Facts"/>.</summary>
    public void Replace(byte[] contextKey, string promptVersion, string modelId, ContextOutcome outcome, string? authorFacts, StepUsage usage, DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(contextKey);

        ContextKey = contextKey;
        PromptVersion = promptVersion;
        ModelId = modelId;
        Outcome = outcome;
        AuthorFacts = outcome == ContextOutcome.Facts ? authorFacts : null;
        InputTokens = usage.InputTokens;
        OutputTokens = usage.OutputTokens;
        CacheReadTokens = usage.CacheReadTokens;
        CacheWriteTokens = usage.CacheWriteTokens;
        CostMicroUsd = usage.CostMicroUsd;
        CreatedAt = createdAt;
    }
}
