using System.Net;
using System.Text.Json;
using AIAnimalFind.Contracts.Ai;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Main.Application.Listings.Matches;
using Main.Application.Observability;
using Microsoft.Extensions.Logging;

namespace Main.Infrastructure.Storage;

/// <summary>
/// Reads the result document the AI service wrote (<c>ai-results/matches/{listingId:N}.json</c>, ADR-0016) for the author's matches. The read is
/// bounded (64 KB, 5 s) and never throws for a storage problem: a document that is missing is <see cref="AiResultsStatus.NotFound"/>, one that
/// cannot be used (storage failure, too large, invalid JSON, another schema version, another listing) is <see cref="AiResultsStatus.Unreadable"/>.
/// An entry with a reason code or a distance band outside the contract lists is dropped, not the document. Nothing from the SDK message or the
/// content reaches a log: a cause code only. Access is by Microsoft Entra only.
/// </summary>
internal sealed class BlobAiResultsReader(BlobContainerClient container, TimeProvider time, ILogger<BlobAiResultsReader> logger) : IAiResultsReader
{
    /// <summary>The most bytes a document may have.</summary>
    internal const int MaxBytes = 64 * 1024;

    /// <summary>The longest a read may take.</summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>The blob name of a listing's result document.</summary>
    public static string BlobName(Guid listingId) => $"matches/{listingId:N}.json";

    public async Task<AiResultsRead> ReadMatchesAsync(Guid listingId, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(Timeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

        byte[] bytes;
        try
        {
            var blob = container.GetBlobClient(BlobName(listingId));
            var options = new BlobDownloadOptions { Range = new HttpRange(0, MaxBytes + 1) };
            var response = await blob.DownloadStreamingAsync(options, linked.Token);
            await using var content = response.Value.Content;
            bytes = await ReadAtMostAsync(content, MaxBytes + 1, linked.Token);
        }
        catch (RequestFailedException exception) when (exception.Status == (int)HttpStatusCode.NotFound)
        {
            return AiResultsRead.NotFound;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Unreadable(listingId, "timeout");
        }
        catch (Exception exception) when (exception is RequestFailedException or AggregateException or HttpRequestException or IOException or TimeoutException or Azure.Identity.AuthenticationFailedException)
        {
            return Unreadable(listingId, "storage");
        }

        if (bytes.Length > MaxBytes)
        {
            return Unreadable(listingId, "too-large");
        }

        return Parse(listingId, bytes);
    }

    private AiResultsRead Parse(Guid listingId, byte[] bytes)
    {
        ListingMatchesV1? document;
        try
        {
            document = JsonSerializer.Deserialize<ListingMatchesV1>(bytes, AiContractJson.Options);
        }
        catch (JsonException)
        {
            return Unreadable(listingId, "invalid-json");
        }

        if (document is null || string.IsNullOrEmpty(document.AnalysisState))
        {
            return Unreadable(listingId, "invalid-json");
        }

        if (document.SchemaVersion != ListingMatchesV1.CurrentSchemaVersion)
        {
            return Unreadable(listingId, "schema");
        }

        if (document.ListingId != listingId)
        {
            return Unreadable(listingId, "listing-mismatch");
        }

        var items = (document.Matches ?? [])
            .Where(IsValid)
            .Select(item => new AiMatchItem(item.CounterpartListingId, item.Score, item.DistanceBand, item.DaysApart, [.. item.Reasons]))
            .ToList();

        return new AiResultsRead(AiResultsStatus.Read, new AiMatchesDocument(document.AnalysisState, document.Notice, items, document.Recomputed, document.Scoring));
    }

    private static bool IsValid(ListingMatchItemV1 item) =>
        item is not null
        && item.Score is >= 0 and <= 1
        && MatchDistanceBands.All.Contains(item.DistanceBand)
        && item.Reasons is not null
        && item.Reasons.All(MatchReasonCodes.All.Contains);

    private static async Task<byte[]> ReadAtMostAsync(Stream stream, int limit, CancellationToken cancellationToken)
    {
        var buffer = new byte[limit];
        var total = 0;
        while (total < limit)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total, limit - total), cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return buffer.AsSpan(0, total).ToArray();
    }

    private AiResultsRead Unreadable(Guid listingId, string cause)
    {
        MainLog.ResultDocumentInvalid(logger, listingId, cause);
        return AiResultsRead.Unreadable;
    }
}
