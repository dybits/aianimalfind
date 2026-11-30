using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Main.Application.MatchEmails;
using Main.Application.Observability;
using Microsoft.Extensions.Logging;

namespace Main.Infrastructure.MatchEmails;

/// <summary>
/// Lists the AI result documents that changed (FEAT-025, ADR-0037): one List Blobs call over the prefix <c>matches/</c> (Storage only, never the database), the
/// <c>LastModified</c> of each blob compared with the start time, oldest first. At most <see cref="MaxPages"/> pages are read; the content of a document is
/// not read here (the bounded <see cref="Storage.BlobAiResultsReader"/> does that). A storage problem is logged as a cause code and answers <see langword="null"/>.
/// </summary>
internal sealed class BlobAiResultsChangeFeed(BlobContainerClient container, ILogger<BlobAiResultsChangeFeed> logger) : IAiResultsChangeFeed
{
    /// <summary>The most pages (of up to 5,000 names) one listing reads.</summary>
    internal const int MaxPages = 10;

    internal const string Prefix = "matches/";

    public async Task<IReadOnlyList<ChangedResult>?> ListChangedAsync(DateTimeOffset since, int max, CancellationToken cancellationToken)
    {
        try
        {
            var names = new List<(string Name, DateTimeOffset? Modified)>();
            var pages = 0;
            await foreach (var page in container.GetBlobsAsync(BlobTraits.None, BlobStates.None, Prefix, cancellationToken).AsPages(pageSizeHint: 5000))
            {
                names.AddRange(page.Values.Select(blob => (blob.Name, blob.Properties.LastModified)));
                if (++pages >= MaxPages)
                {
                    break;
                }
            }

            return Pick(names, since, max);
        }
        catch (Exception exception) when (exception is RequestFailedException or AggregateException or HttpRequestException or IOException or TimeoutException or Azure.Identity.AuthenticationFailedException)
        {
            MainLog.MatchScanFailed(logger, exception is RequestFailedException ? "storage" : "transport");
            return null;
        }
    }

    /// <summary>The documents modified at or after <paramref name="since"/>, oldest first, at most <paramref name="max"/>; names that are not a result document are ignored.</summary>
    internal static IReadOnlyList<ChangedResult> Pick(IEnumerable<(string Name, DateTimeOffset? Modified)> blobs, DateTimeOffset since, int max)
    {
        ArgumentNullException.ThrowIfNull(blobs);

        var picked = new List<ChangedResult>();
        foreach (var (name, modified) in blobs)
        {
            if (modified is { } time && time >= since && TryListingId(name, out var id))
            {
                picked.Add(new ChangedResult(id, time));
            }
        }

        return [.. picked.OrderBy(item => item.LastModified).ThenBy(item => item.ListingId).Take(max)];
    }

    /// <summary>The listing id of a blob named <c>matches/{listingId:N}.json</c>.</summary>
    internal static bool TryListingId(string blobName, out Guid listingId)
    {
        listingId = Guid.Empty;
        const string Suffix = ".json";
        if (!blobName.StartsWith(Prefix, StringComparison.Ordinal) || !blobName.EndsWith(Suffix, StringComparison.Ordinal))
        {
            return false;
        }

        var text = blobName[Prefix.Length..^Suffix.Length];
        return text.Length == 32 && Guid.TryParseExact(text, "N", out listingId) && listingId != Guid.Empty;
    }
}
