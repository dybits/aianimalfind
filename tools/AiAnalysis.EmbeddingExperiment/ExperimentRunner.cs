using System.Globalization;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Chain;
using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;
using AiAnalysis.Evaluation;

namespace AiAnalysis.EmbeddingExperiment;

/// <summary>What one run did: how many listings, how many texts reproduce the hash stored by the service, how many embedding calls were made.</summary>
/// <param name="Listings">Listings of the export.</param>
/// <param name="HashChecked">Listings whose stored text hash could be compared (text version 1 only).</param>
/// <param name="HashMatched">Listings whose rebuilt text has exactly the stored hash.</param>
/// <param name="EmbeddingCalls">Embedding requests made (0 in a dry run).</param>
internal sealed record ExperimentResult(int Listings, int HashChecked, int HashMatched, int EmbeddingCalls);

/// <summary>
/// Builds the K1 labelled set from the export: the text of every listing is made by the product's <see cref="EmbeddingText.Build"/> (the branch's own
/// text), embedded through <see cref="ITextEmbeddingProvider"/>, and written with the traits and the labels. A dry run (no embedder) only builds the
/// texts and compares them with the hashes the service stored, so the export and the rebuild can be trusted before any embedding call is paid for.
/// </summary>
internal sealed class ExperimentRunner(ITextEmbeddingProvider? embedder, TextWriter output)
{
    public async Task<(LabelledSet? Set, ExperimentResult Result)> RunAsync(
        IReadOnlyList<ExportedListing> export,
        IReadOnlyList<K1Label> labels,
        Guid? reportedLostId,
        string? reportedFoundRef,
        string? showText,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(export);
        ArgumentNullException.ThrowIfNull(labels);

        var refOf = labels.ToDictionary(label => label.Id, label => label.Ref);
        if (reportedLostId is { } reported)
        {
            refOf[reported] = "R1L";
        }

        var missing = labels.Count(label => export.All(listing => listing.Id != label.Id));
        if (missing > 0)
        {
            throw new ExperimentException($"{missing} K1 listings are not in the export.");
        }

        if (export.Any(listing => !refOf.ContainsKey(listing.Id)))
        {
            throw new ExperimentException("The export holds a listing that has no K1 label.");
        }

        var checkedHashes = 0;
        var matched = 0;
        var calls = 0;
        var evaluated = new List<EvalListing>();
        foreach (var listing in export)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var text = EmbeddingText.Build(listing.Traits, listing.AuthorFacts);
            if (EmbeddingText.Version == 1 && listing.StoredTraitsHash is { } stored)
            {
                checkedHashes++;
                if (string.Equals(Convert.ToHexString(EmbeddingText.Hash(text)), stored, StringComparison.OrdinalIgnoreCase))
                {
                    matched++;
                }
            }

            var label = refOf[listing.Id];
            if (string.Equals(label, showText, StringComparison.Ordinal))
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"text of {label} (text version {EmbeddingText.Version}): {text}"));
            }

            var vector = new float[1];
            if (embedder is not null)
            {
                vector = await embedder.EmbedAsync(text, cancellationToken);
                calls++;
            }

            evaluated.Add(new EvalListing(
                listing.Id,
                listing.Kind,
                listing.Species,
                listing.OccurredOn,
                new GeoPoint(listing.Latitude, listing.Longitude),
                listing.AuthorRef,
                vector,
                label,
                new ConflictTraits(listing.Traits.Size?.Value, listing.Traits.Size?.Confidence ?? 0, listing.Traits.Colours)));
        }

        var result = new ExperimentResult(export.Count, checkedHashes, matched, calls);
        if (embedder is null)
        {
            return (null, result);
        }

        var pairs = new List<EvalPair>();
        foreach (var group in labels.Where(label => label.Pair is not null).GroupBy(label => label.Pair))
        {
            var lost = group.SingleOrDefault(label => label.Kind == ListingKind.Lost);
            var found = group.SingleOrDefault(label => label.Kind == ListingKind.Found);
            if (lost is null || found is null)
            {
                throw new ExperimentException("A K1 pair does not have exactly one Lost and one Found listing.");
            }

            pairs.Add(new EvalPair(lost.Id, found.Id));
        }

        EvalPair? reportedPair = null;
        if (reportedLostId is { } lostId && reportedFoundRef is not null)
        {
            var found = labels.SingleOrDefault(label => label.Ref == reportedFoundRef) ?? throw new ExperimentException("The reported Found label is not in the K1 listings file.");
            reportedPair = new EvalPair(lostId, found.Id);
        }

        return (new LabelledSet(evaluated, pairs, reportedPair, EmbeddingText.Version), result);
    }
}
