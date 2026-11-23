namespace AiAnalysis.Domain;

/// <summary>
/// A suggested pair of a Lost and a Found listing (<c>ai.MatchCandidates</c>, FEAT-017). One row serves both sides: the Lost listing id is always
/// first, the score is symmetric. Derived data: it can be recomputed from the listings and embeddings, so it holds no personal data.
/// </summary>
public sealed class MatchCandidate
{
    // For EF Core.
    private MatchCandidate()
    {
        ModelId = string.Empty;
    }

    public MatchCandidate(Guid lostListingId, Guid foundListingId, decimal score, decimal similarity, int distanceMetres, int daysApart, int reasonMask, string modelId, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrEmpty(modelId);

        LostListingId = lostListingId;
        FoundListingId = foundListingId;
        Score = score;
        Similarity = similarity;
        DistanceMetres = distanceMetres;
        DaysApart = (short)Math.Clamp(daysApart, short.MinValue, short.MaxValue);
        ReasonMask = reasonMask;
        ModelId = modelId;
        ComputedAt = now;
    }

    public Guid LostListingId { get; private set; }

    public Guid FoundListingId { get; private set; }

    /// <summary>0 to 1, three decimals.</summary>
    public decimal Score { get; private set; }

    /// <summary>The similarity component, 0 to 1, three decimals.</summary>
    public decimal Similarity { get; private set; }

    public int DistanceMetres { get; private set; }

    /// <summary>The Found date minus the Lost date in days (signed).</summary>
    public short DaysApart { get; private set; }

    /// <summary>The bit mask of the reason codes.</summary>
    public int ReasonMask { get; private set; }

    public string ModelId { get; private set; }

    public DateTimeOffset ComputedAt { get; private set; }

    /// <summary>The other side of the pair as seen from <paramref name="listingId"/>.</summary>
    public Guid CounterpartOf(Guid listingId) => listingId == LostListingId ? FoundListingId : LostListingId;

    /// <summary>True when everything a document shows is equal (the score, the band inputs, the days, the reasons).</summary>
    public bool SameResult(MatchCandidate other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return Score == other.Score && Similarity == other.Similarity && DistanceMetres == other.DistanceMetres && DaysApart == other.DaysApart
            && ReasonMask == other.ReasonMask && ModelId == other.ModelId;
    }

    /// <summary>Takes over the result of a newer computation of the same pair.</summary>
    public void Update(MatchCandidate newer)
    {
        ArgumentNullException.ThrowIfNull(newer);

        Score = newer.Score;
        Similarity = newer.Similarity;
        DistanceMetres = newer.DistanceMetres;
        DaysApart = newer.DaysApart;
        ReasonMask = newer.ReasonMask;
        ModelId = newer.ModelId;
        ComputedAt = newer.ComputedAt;
    }
}
