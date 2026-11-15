using AiAnalysis.Application.Abstractions;
using AiAnalysis.Domain;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.Application.Projection;

/// <summary>
/// Writes the result document <c>ai-results/matches/{listingId:N}.json</c> of a listing (<see cref="ListingMatchesV1"/>): the analysis state,
/// the notice and - once matching exists - the best counterparts. Main reads it for the author. Only codes and ids ever reach the document.
/// </summary>
public sealed class ResultProjector(IAiResultsWriter writer, TimeProvider time)
{
    /// <summary>Builds the document of a listing (pure apart from the clock).</summary>
    public ListingMatchesV1 Build(AiListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        return new ListingMatchesV1
        {
            SchemaVersion = ListingMatchesV1.CurrentSchemaVersion,
            ListingId = listing.ListingId,
            SourceVersion = listing.SourceVersion,
            ComputedAt = time.GetUtcNow(),
            ModelId = listing.Embedding?.ModelId,
            AnalysisState = listing.AnalysisState.ToString(),
            Notice = listing.Notice == ListingNotice.None ? null : listing.Notice.ToString(),
            Matches = [],
        };
    }

    /// <summary>Writes the document of the listing.</summary>
    public Task WriteAsync(AiListing listing, CancellationToken cancellationToken) =>
        writer.WriteMatchesAsync(Build(listing), cancellationToken);
}
