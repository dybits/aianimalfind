namespace Main.Domain.MatchNotices;

/// <summary>
/// The single row (<c>Id = 1</c>) that remembers how far the planner has read the AI result documents and when the go-live baseline was recorded
/// (FEAT-025, BR-11). No row means the baseline has not been recorded yet: everything found is then recorded as skipped and nothing is mailed.
/// </summary>
public sealed class MatchNoticeCursor
{
    /// <summary>The only key value.</summary>
    public const byte SingleId = 1;

    // For EF Core.
    private MatchNoticeCursor()
    {
    }

    public byte Id { get; private set; } = SingleId;

    /// <summary>The last-modified time of the newest result document that was processed.</summary>
    public DateTimeOffset ResultsWatermark { get; private set; }

    /// <summary>When the baseline was recorded (the go-live of the feature).</summary>
    public DateTimeOffset BaselineAt { get; private set; }

    /// <summary>The cursor of a baseline recorded now.</summary>
    public static MatchNoticeCursor Start(DateTimeOffset now) => new() { ResultsWatermark = now, BaselineAt = now };

    /// <summary>Moves the watermark forward (never back).</summary>
    public void Advance(DateTimeOffset watermark)
    {
        if (watermark > ResultsWatermark)
        {
            ResultsWatermark = watermark;
        }
    }
}
