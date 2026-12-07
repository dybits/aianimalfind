using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Chain;
using Microsoft.Extensions.Options;

namespace AiAnalysis.Application.Matching;

/// <summary>
/// The scoring fingerprint a result document may carry (FEAT-032, ADR-0042): the current fingerprint when the rescoring sweep for it has finished (so every stored pair
/// is on the current scale), otherwise <see langword="null"/>. Main sends match e-mails only for documents that carry it, so a deploy in any order cannot mail old-scale
/// scores. Reads the control blob (storage only); a positive answer is remembered for the life of the process, a negative one for a few minutes.
/// </summary>
public sealed class ScoringStamp(IScoringControlStore control, ITextEmbeddingProvider embeddings, IOptions<MatchingOptions> matching, TimeProvider time)
{
    private static readonly TimeSpan _negativeFor = TimeSpan.FromMinutes(5);

    private string? _confirmed;
    private DateTimeOffset? _checkedAt;

    /// <summary>The fingerprint to write into a document, or <see langword="null"/> while the sweep for the current settings is pending or unfinished.</summary>
    public async Task<string?> CurrentAsync(CancellationToken cancellationToken)
    {
        var fingerprint = ScoringFingerprint.Compute(matching.Value, EmbeddingText.EmbeddingId(embeddings.ModelId));
        if (_confirmed == fingerprint)
        {
            return fingerprint;
        }

        var now = time.GetUtcNow();
        if (_checkedAt is { } last && now - last < _negativeFor)
        {
            return null;
        }

        var state = await control.ReadAsync(cancellationToken);
        _checkedAt = now;
        if (state is { Completed: true } && state.Fingerprint == fingerprint)
        {
            _confirmed = fingerprint;
            return fingerprint;
        }

        return null;
    }
}
