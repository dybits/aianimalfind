using System.Globalization;
using System.Net;
using System.Text.Json;
using AIAnimalFind.Contracts.Ai;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Main.Infrastructure.Outbox;

namespace Main.Infrastructure.Storage;

/// <summary>
/// Writes the listing state documents (<c>listing-state/{listingId:N}.json</c>, ADR-0016) with optimistic concurrency: the blob carries the
/// document's <c>version</c> in its metadata, a document is written only when it is newer than the stored one (<c>If-Match</c> on the ETag
/// that was read, or <c>If-None-Match: *</c> for a new blob), and a lost race (412/409) is re-read and retried. Access is by Microsoft Entra
/// only. Every storage failure becomes a <see cref="ListingStateWriteException"/> without the SDK message.
/// </summary>
internal sealed class BlobListingStateWriter(BlobContainerClient container) : IListingStateWriter
{
    internal const string VersionMetadataKey = "version";
    internal const string ContentType = "application/json";
    internal const int MaxAttempts = 3;

    public async Task<ListingStateWriteResult> WriteAsync(ListingStateV1 document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);

        var blob = container.GetBlobClient(BlobName(document.ListingId));
        var content = BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(document, AiContractJson.Options));

        try
        {
            for (var attempt = 0; attempt < MaxAttempts; attempt++)
            {
                var stored = await TryGetStoredAsync(blob, cancellationToken);
                if (stored is { Version: { } storedVersion } && storedVersion >= document.Version)
                {
                    return ListingStateWriteResult.Stale;
                }

                var options = new BlobUploadOptions
                {
                    HttpHeaders = new BlobHttpHeaders { ContentType = ContentType },
                    Metadata = new Dictionary<string, string> { [VersionMetadataKey] = document.Version.ToString(CultureInfo.InvariantCulture) },
                    Conditions = stored is null
                        ? new BlobRequestConditions { IfNoneMatch = ETag.All }
                        : new BlobRequestConditions { IfMatch = stored.ETag },
                };

                try
                {
                    await blob.UploadAsync(content, options, cancellationToken);
                    return ListingStateWriteResult.Written;
                }
                catch (RequestFailedException exception) when (exception.Status is (int)HttpStatusCode.PreconditionFailed or (int)HttpStatusCode.Conflict)
                {
                    // Someone wrote in between: read again and decide again.
                }
            }
        }
        catch (Exception exception) when (exception is RequestFailedException or AggregateException or HttpRequestException or IOException or TimeoutException or Azure.Identity.AuthenticationFailedException)
        {
            throw new ListingStateWriteException("The listing state store is unavailable.", exception);
        }

        throw new ListingStateWriteException("The listing state document kept changing; it will be written again later.");
    }

    /// <summary>The blob name of a listing's state document.</summary>
    public static string BlobName(Guid listingId) => $"{listingId:N}.json";

    private static async Task<StoredState?> TryGetStoredAsync(BlobClient blob, CancellationToken cancellationToken)
    {
        try
        {
            var properties = (await blob.GetPropertiesAsync(cancellationToken: cancellationToken)).Value;
            long? version = properties.Metadata.TryGetValue(VersionMetadataKey, out var text)
                && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null;
            return new StoredState(properties.ETag, version);
        }
        catch (RequestFailedException exception) when (exception.Status == (int)HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    private sealed record StoredState(ETag ETag, long? Version);
}
