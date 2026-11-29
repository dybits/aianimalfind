using Main.Application.Observability;
using Main.Domain.Listings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.Listings.ChipMatching;

/// <summary>
/// The chip step of create and edit (FEAT-017 US-2, US-3): after the commit it decides whether the saved listing has a live chip match so that
/// the Web client can redirect. It never fails the request: any error means "no match" (BR-3). Nothing it logs or counts contains the chip.
/// </summary>
public sealed class ChipMatchStep(
    IChipMatchQueries queries,
    IOptions<ChipMatchingOptions> options,
    MainMetrics metrics,
    ILogger<ChipMatchStep> logger)
{
    /// <summary>Whether an edit that changed the chip from <paramref name="before"/> to <paramref name="after"/> needs a lookup.</summary>
    public bool ShouldLookupAfterEdit(string? before, string? after) =>
        !string.Equals(before, after, StringComparison.Ordinal) && ChipNumber.MatchKeyOf(after, options.Value.MinKeyLength) is not null;

    /// <summary>True when the saved listing has a live chip match. Without a key (no chip, or a short one) no query runs.</summary>
    public async Task<bool> LookupAsync(Listing listing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listing);

        var key = ChipNumber.MatchKeyOf(listing.ChipNumber, options.Value.MinKeyLength);
        if (key is null)
        {
            return false;
        }

        try
        {
            var found = await queries.FindForRedirectAsync(listing.Id, listing.Type, listing.AuthorId, key, 1, cancellationToken);
            var match = found.Items.Count > 0;
            metrics.ChipLookup(match ? "match" : "none");
            if (match)
            {
                MainLog.ChipMatchFound(logger, listing.Id, found.Items[0].Id);
            }

            return match;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            metrics.ChipLookup("failed");
            MainLog.ChipLookupFailed(logger, listing.Id, exception.GetType().Name);
            return false;
        }
    }
}
