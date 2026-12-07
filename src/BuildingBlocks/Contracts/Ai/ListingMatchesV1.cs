using System.Text.Json.Serialization;

namespace AIAnimalFind.Contracts.Ai;

/// <summary>
/// The result document the AI service writes to <c>ai-results/matches/{listingId:N}.json</c> (ADR-0016) and Main reads for the listing's
/// author. Carries ids, scores and codes only - never traits, descriptions or model text. PR 1 of FEAT-007 writes the document with an
/// analysis state and an empty <see cref="Matches"/> list; the matching feature fills the list.
/// </summary>
public sealed record ListingMatchesV1
{
    /// <summary>The only schema version that exists.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>The contract version; readers ignore any value other than <see cref="CurrentSchemaVersion"/>.</summary>
    public required int SchemaVersion { get; init; }

    /// <summary>The listing the matches are for.</summary>
    public required Guid ListingId { get; init; }

    /// <summary>The <see cref="ListingStateV1.Version"/> this result was computed from.</summary>
    public required long SourceVersion { get; init; }

    /// <summary>When the result was computed (UTC).</summary>
    public required DateTimeOffset ComputedAt { get; init; }

    /// <summary>The embedding model id the result is based on; absent while nothing is embedded.</summary>
    public string? ModelId { get; init; }

    /// <summary><c>Pending</c>, <c>Analysing</c>, <c>Analysed</c>, <c>Unusable</c>, <c>Failed</c>, <c>Disabled</c> or <c>Held</c> (FEAT-017: analysis is on hold because of a chip match).</summary>
    public required string AnalysisState { get; init; }

    /// <summary><c>null</c> or <c>DifferentAnimalPhoto</c>.</summary>
    public string? Notice { get; init; }

    /// <summary>
    /// <c>true</c> when a scoring or text change (not a listing change) made the AI service rewrite this document (FEAT-032). Main records its strong
    /// pairs without sending e-mails. Absent means <c>false</c>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Recomputed { get; init; }

    /// <summary>
    /// The scoring fingerprint the stored pairs are on (FEAT-032): written only after the rescoring sweep for the current scoring settings has finished, so
    /// every pair in the document is on the current scale. Absent in documents of an older service, and while a sweep is pending or unfinished. Main sends a
    /// match e-mail only for a document that carries it (a document without it is recorded without e-mails), so a mixed deploy order can never mail old-scale scores.
    /// </summary>
    public string? Scoring { get; init; }

    /// <summary>The best counterparts, best first (at most <c>Matching:MaxStored</c> of AiAnalysis, 50 by default; scores from 0.05).</summary>
    public required IReadOnlyList<ListingMatchItemV1> Matches { get; init; }
}

/// <summary>One suggested counterpart.</summary>
/// <param name="CounterpartListingId">The other listing.</param>
/// <param name="Score">The match score, 0 to 1 (three decimals).</param>
/// <param name="DistanceBand"><c>Under1Km</c>, <c>From1To5Km</c>, <c>From5To20Km</c> or <c>Over20Km</c>.</param>
/// <param name="DaysApart">The day difference between the two dates.</param>
/// <param name="Reasons">Reason codes the UI turns into text.</param>
public sealed record ListingMatchItemV1(
    Guid CounterpartListingId,
    double Score,
    string DistanceBand,
    int DaysApart,
    IReadOnlyList<string> Reasons);
