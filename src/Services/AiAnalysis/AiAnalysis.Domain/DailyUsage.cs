namespace AiAnalysis.Domain;

/// <summary>The AI usage of one UTC day (<c>ai.DailyUsage</c>): calls, tokens and the estimated cost. The counters are changed by atomic SQL, never read-modify-write.</summary>
public sealed class DailyUsage
{
    // For EF Core.
    private DailyUsage()
    {
    }

    public DateOnly Day { get; private set; }

    public int ClaudeCalls { get; private set; }

    public int EmbeddingCalls { get; private set; }

    public long InputTokens { get; private set; }

    public long OutputTokens { get; private set; }

    public long CacheReadTokens { get; private set; }

    public long CostMicroUsd { get; private set; }
}
