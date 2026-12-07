using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AiAnalysis.Application.Chain;

namespace AiAnalysis.Application.Matching;

/// <summary>
/// A short hash of everything that decides the stored scores (FEAT-032, ADR-0042): the scoring version, every scoring setting, the embedding text
/// version and the composed embedding id. The daily run compares it with the one recorded after the last rescoring sweep; a difference makes the
/// sweep due. Settings that do not change a score (<see cref="MatchingOptions.MaxCounterpartRewrites"/>, <see cref="MatchingOptions.RescoreBudget"/>)
/// are ignored. Pure.
/// </summary>
public static class ScoringFingerprint
{
    /// <summary>Raise it when the scoring code changes in a way no setting shows (a new factor, another rounding).</summary>
    public const int ScoringVersion = 1;

    /// <summary>The fingerprint (16 lowercase hex characters) of the settings and the embedding id the provider makes now.</summary>
    public static string Compute(MatchingOptions options, string embeddingId)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrEmpty(embeddingId);

        var text = string.Join(
            '|',
            [
                Number(ScoringVersion),
                Number(EmbeddingText.Version),
                embeddingId,
                Number(options.SimilarityFloor),
                Number(options.SimilarityCeiling),
                Number(options.DistanceStepKm),
                Number(options.DistanceLossPerStep),
                Number(options.LateStepDays),
                Number(options.LateLossPerStep),
                Number(options.EarlyHalfLifeDays),
                Number(options.StoredMinScore),
                Number(options.TopK),
                Number(options.MaxStored),
                Number(options.MinConflictConfidence),
                Number(options.ColourConflictFactor),
                Number(options.SizeConflictFactor),
                Number(options.ColourEvidenceMinConfidence),
            ]);

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))[..8]);
    }

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
