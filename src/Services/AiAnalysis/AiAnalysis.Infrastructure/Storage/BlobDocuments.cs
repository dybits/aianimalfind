using System.Globalization;
using System.Net;
using System.Text.Json;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Reconcile;
using AIAnimalFind.Contracts.Ai;
using Azure;
using Azure.Core;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace AiAnalysis.Infrastructure.Storage;

/// <summary>The Blob client settings shared by every client of the service: bounded retries and a short network timeout.</summary>
internal static class BlobClients
{
    public static BlobClientOptions Options() => new()
    {
        Retry =
        {
            Mode = RetryMode.Exponential,
            MaxRetries = 3,
            NetworkTimeout = TimeSpan.FromSeconds(30),
        },
    };
}

/// <summary>Reads <c>listing-state/{listingId:N}.json</c> (Main writes it). At most 64 KB; anything else is invalid.</summary>
internal sealed class BlobListingStateReader(BlobContainerClient container) : IListingStateReader
{
    internal const int MaxBytes = 64 * 1024;

    public async Task<StateDocumentRead> ReadAsync(string blobName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blobName);

        // The caller has checked the name against the strict pattern; the container is fixed, so no path can be chosen from outside.
        var blob = container.GetBlobClient(blobName);
        try
        {
            var response = await blob.DownloadStreamingAsync(cancellationToken: cancellationToken);
            await using var stream = response.Value.Content;
            if (response.Value.Details.ContentLength > MaxBytes)
            {
                return new StateDocumentRead(StateReadStatus.Invalid, null);
            }

            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken);
            if (buffer.Length > MaxBytes)
            {
                return new StateDocumentRead(StateReadStatus.Invalid, null);
            }

            var document = JsonSerializer.Deserialize<ListingStateV1>(buffer.ToArray(), AiContractJson.Options);
            return document is null
                ? new StateDocumentRead(StateReadStatus.Invalid, null)
                : new StateDocumentRead(StateReadStatus.Read, document, response.Value.Details.ETag.ToString());
        }
        catch (RequestFailedException exception) when (exception.Status == (int)HttpStatusCode.NotFound)
        {
            return new StateDocumentRead(StateReadStatus.NotFound, null);
        }
        catch (JsonException)
        {
            return new StateDocumentRead(StateReadStatus.Invalid, null);
        }
    }

    public async Task<StateExistence> GetStateAsync(string blobName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blobName);

        try
        {
            var properties = (await container.GetBlobClient(blobName).GetPropertiesAsync(cancellationToken: cancellationToken)).Value;
            var version = StateBlobVersion.Of(properties.Metadata);
            return version == ListingStateV1.ErasedVersion ? StateExistence.Erased
                : version >= ListingStateV1.PurgedVersion ? StateExistence.Purged
                : StateExistence.Present;
        }
        catch (RequestFailedException exception) when (exception.Status == (int)HttpStatusCode.NotFound)
        {
            return StateExistence.Missing;
        }
    }
}

/// <summary>The <c>version</c> metadata of a state blob as a number (Main writes it with the document).</summary>
internal static class StateBlobVersion
{
    internal const string MetadataKey = "version";

    public static long? Of(IDictionary<string, string>? metadata) =>
        metadata is not null
        && metadata.TryGetValue(MetadataKey, out var text)
        && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            ? version
            : null;
}

/// <summary>Deletes processed erasure tombstones (ADR-0038) with <c>If-Match</c>. Needs the delete-only role of INFRA-018; a refusal (403) is reported, never thrown.</summary>
internal sealed class BlobListingStateRemover(BlobContainerClient container) : IListingStateRemover
{
    public async Task<StateDeleteResult> DeleteIfUnchangedAsync(string blobName, string? etag, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blobName);

        var conditions = etag is null ? null : new BlobRequestConditions { IfMatch = new ETag(etag) };
        try
        {
            var deleted = await container.GetBlobClient(blobName).DeleteIfExistsAsync(DeleteSnapshotsOption.None, conditions, cancellationToken);
            return deleted.Value ? StateDeleteResult.Deleted : StateDeleteResult.AlreadyGone;
        }
        catch (RequestFailedException exception) when (exception.Status == (int)HttpStatusCode.NotFound)
        {
            return StateDeleteResult.AlreadyGone;
        }
        catch (RequestFailedException exception) when (exception.Status == (int)HttpStatusCode.PreconditionFailed)
        {
            return StateDeleteResult.Changed;
        }
        catch (RequestFailedException exception) when (exception.Status == (int)HttpStatusCode.Forbidden)
        {
            return StateDeleteResult.Forbidden;
        }
    }
}

/// <summary>Lists the erasure and purge tombstones (<c>version</c> at least <see cref="ListingStateV1.PurgedVersion"/>) of <c>listing-state</c> by their <c>version</c> metadata (no download, no database). The whole container is paged through (names and metadata only, no cap): a cap would leave the same tail unseen every day.</summary>
internal sealed class BlobErasureTombstoneLister(BlobContainerClient container) : IErasureTombstoneLister
{
    public async Task<ErasureTombstoneList> ListAsync(CancellationToken cancellationToken)
    {
        var names = new List<string>();
        await foreach (var item in container.GetBlobsAsync(BlobTraits.Metadata, BlobStates.None, prefix: null, cancellationToken))
        {
            if (StateDocumentRules.IsStateBlobName(item.Name) && StateBlobVersion.Of(item.Metadata) >= ListingStateV1.PurgedVersion)
            {
                names.Add(item.Name);
            }
        }

        return new ErasureTombstoneList(names, Truncated: false);
    }
}

/// <summary>Reads photo bytes from the private <c>photos</c> container; the thumbnail replaces a full-size photo that is too large for the API.</summary>
internal sealed class BlobPhotoReader(BlobContainerClient container) : IPhotoReader
{
    private const string FullSuffix = "/full.jpg";
    private const string ThumbSuffix = "/thumb.jpg";

    public async Task<byte[]?> ReadAsync(string fullBlobName, int maxBytes, CancellationToken cancellationToken)
    {
        // The name is built by StateDocumentRules.PhotoBlobName from two GUIDs (and checked against the document), never taken from a URL.
        if (!fullBlobName.EndsWith(FullSuffix, StringComparison.Ordinal))
        {
            throw new ArgumentException("Not a full-size photo blob name.", nameof(fullBlobName));
        }

        var full = await TryReadAsync(fullBlobName, maxBytes, cancellationToken);
        if (full.Found && full.Content is not null)
        {
            return full.Content;
        }

        if (!full.TooLarge)
        {
            return null;
        }

        var thumb = await TryReadAsync(fullBlobName[..^FullSuffix.Length] + ThumbSuffix, maxBytes, cancellationToken);
        return thumb.Content;
    }

    private async Task<(bool Found, bool TooLarge, byte[]? Content)> TryReadAsync(string name, int maxBytes, CancellationToken cancellationToken)
    {
        try
        {
            var response = await container.GetBlobClient(name).DownloadStreamingAsync(cancellationToken: cancellationToken);
            await using var stream = response.Value.Content;
            if (response.Value.Details.ContentLength > maxBytes)
            {
                return (true, true, null);
            }

            using var buffer = new MemoryStream((int)response.Value.Details.ContentLength);
            await stream.CopyToAsync(buffer, cancellationToken);
            return (true, false, buffer.ToArray());
        }
        catch (RequestFailedException exception) when (exception.Status == (int)HttpStatusCode.NotFound)
        {
            return (false, false, null);
        }
    }
}

/// <summary>Writes and removes <c>ai-results/matches/{listingId:N}.json</c> and <c>flags/{listingId:N}.json</c> (this service is their only writer).</summary>
internal sealed class BlobAiResultsWriter(BlobContainerClient container) : IAiResultsWriter
{
    internal static string MatchesName(Guid listingId) => $"matches/{listingId:N}.json";

    internal static string FlagsName(Guid listingId) => $"flags/{listingId:N}.json";

    public async Task WriteMatchesAsync(ListingMatchesV1 document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);

        var content = BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(document, AiContractJson.Options));
        var options = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = "application/json" },
            Metadata = new Dictionary<string, string> { ["sourceVersion"] = document.SourceVersion.ToString(CultureInfo.InvariantCulture) },
        };
        await container.GetBlobClient(MatchesName(document.ListingId)).UploadAsync(content, options, cancellationToken);
    }

    public async Task DeleteResultsAsync(Guid listingId, CancellationToken cancellationToken)
    {
        await container.GetBlobClient(MatchesName(listingId)).DeleteIfExistsAsync(cancellationToken: cancellationToken);
        await container.GetBlobClient(FlagsName(listingId)).DeleteIfExistsAsync(cancellationToken: cancellationToken);
    }
}

/// <summary>The control blob <c>ai-control/match-scoring.json</c> of the rescoring sweep (FEAT-032): an unconditional overwrite, because only the daily run writes it.</summary>
internal sealed class BlobScoringControlStore(BlobContainerClient container) : IScoringControlStore
{
    internal const string BlobName = "match-scoring.json";

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public async Task<ScoringControlState?> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var response = await container.GetBlobClient(BlobName).DownloadContentAsync(cancellationToken);
            var document = JsonSerializer.Deserialize<ControlDocument>(response.Value.Content.ToArray(), _json);
            return document is { Fingerprint: { Length: > 0 } fingerprint }
                ? new ScoringControlState(fingerprint, document.Phase, document.Cursor, document.Completed, document.UpdatedAt, document.Failed is { Count: > 0 } ? document.Failed : null, document.Phase1Open, document.Phase1Cursor)
                : null;
        }
        catch (RequestFailedException exception) when (exception.Status == (int)HttpStatusCode.NotFound)
        {
            return null;
        }
        catch (JsonException)
        {
            // A damaged control blob counts as "nothing recorded": the sweep runs again (idempotent).
            return null;
        }
    }

    public async Task WriteAsync(ScoringControlState state, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);

        var document = new ControlDocument(state.Fingerprint, state.Phase, state.Cursor, state.Completed, state.UpdatedAt, state.Failed is { Count: > 0 } ? state.Failed.ToDictionary(entry => entry.Key, entry => entry.Value) : null, state.Phase1Open, state.Phase1Cursor);
        await container.GetBlobClient(BlobName).UploadAsync(
            BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(document, _json)),
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = "application/json" } },
            cancellationToken);
    }

    private sealed record ControlDocument(string Fingerprint, int Phase, Guid? Cursor, bool Completed, DateTimeOffset UpdatedAt, Dictionary<Guid, int>? Failed = null, bool Phase1Open = false, Guid? Phase1Cursor = null);
}

/// <summary>The marker blob <c>ai-control/next-due.json</c> in the function's own storage account.</summary>
internal sealed class BlobMaintenanceMarker(BlobContainerClient container) : IMaintenanceMarker
{
    internal const string BlobName = "next-due.json";
    private const int MaxAttempts = 3;

    public async Task<DateTimeOffset?> GetNextDueAsync(CancellationToken cancellationToken)
    {
        var current = await ReadAsync(cancellationToken);
        return current?.Due;
    }

    public Task SetNextDueAsync(DateTimeOffset due, CancellationToken cancellationToken) => WriteAsync(due, keepEarlier: true, cancellationToken);

    public Task ReplaceAsync(DateTimeOffset due, CancellationToken cancellationToken) => WriteAsync(due, keepEarlier: false, cancellationToken);

    // One conditional write (If-None-Match: * for a new marker, If-Match for an existing one); a lost race is read again, and giving up is an error
    // (the caller's invocation is retried), never a silent loss of the due time.
    private async Task WriteAsync(DateTimeOffset due, bool keepEarlier, CancellationToken cancellationToken)
    {
        var blob = container.GetBlobClient(BlobName);
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var current = await ReadAsync(cancellationToken);
            if (keepEarlier && current is { Due: var existing } && existing <= due)
            {
                return;
            }

            var options = new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders { ContentType = "application/json" },
                Conditions = current is null
                    ? new BlobRequestConditions { IfNoneMatch = ETag.All }
                    : new BlobRequestConditions { IfMatch = current.Value.ETag },
            };

            try
            {
                await blob.UploadAsync(BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(new MarkerDocument(due))), options, cancellationToken);
                return;
            }
            catch (RequestFailedException exception) when (exception.Status is (int)HttpStatusCode.PreconditionFailed or (int)HttpStatusCode.Conflict)
            {
                // Someone wrote it in between: read again.
            }
        }

        throw new InvalidOperationException("The maintenance marker could not be written after " + MaxAttempts + " attempts.");
    }

    public async Task ClearAsync(CancellationToken cancellationToken) =>
        await container.GetBlobClient(BlobName).DeleteIfExistsAsync(cancellationToken: cancellationToken);

    private async Task<(DateTimeOffset Due, ETag ETag)?> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var response = await container.GetBlobClient(BlobName).DownloadContentAsync(cancellationToken);
            var document = JsonSerializer.Deserialize<MarkerDocument>(response.Value.Content.ToArray());
            return document is null ? null : (document.NextDueAt, response.Value.Details.ETag);
        }
        catch (RequestFailedException exception) when (exception.Status == (int)HttpStatusCode.NotFound)
        {
            return null;
        }
        catch (JsonException)
        {
            // A damaged marker counts as "nothing known": the next deferral writes a fresh one.
            return null;
        }
    }

    private sealed record MarkerDocument(DateTimeOffset NextDueAt);
}

/// <summary>Lists the Event Grid dead letters. A dead-letter blob holds the undelivered events as JSON; their subjects name the state documents.</summary>
internal sealed class BlobDeadLetterReader(BlobContainerClient container) : IDeadLetterReader
{
    private const int MaxBlobs = 100;
    private const int MaxBytes = 1024 * 1024;
    private const string Marker = "/blobs/";

    public async Task<IReadOnlyList<DeadLetter>> ListAsync(CancellationToken cancellationToken)
    {
        var letters = new List<DeadLetter>();
        await foreach (var item in container.GetBlobsAsync(cancellationToken: cancellationToken))
        {
            if (letters.Count >= MaxBlobs)
            {
                break;
            }

            letters.Add(new DeadLetter(item.Name, await ReadNamesAsync(item.Name, item.Properties.ContentLength, cancellationToken)));
        }

        return letters;
    }

    public async Task DeleteAsync(string blobName, CancellationToken cancellationToken) =>
        await container.GetBlobClient(blobName).DeleteIfExistsAsync(cancellationToken: cancellationToken);

    /// <summary>The state document names an Event Grid dead-letter payload points at (events of other containers or shapes are ignored).</summary>
    internal static IReadOnlyList<string> ParseNames(string json)
    {
        var names = new List<string>();
        try
        {
            using var document = JsonDocument.Parse(json);
            var events = document.RootElement.ValueKind == JsonValueKind.Array ? document.RootElement.EnumerateArray().ToList() : [document.RootElement];
            foreach (var item in events)
            {
                if (item.ValueKind == JsonValueKind.Object
                    && item.TryGetProperty("subject", out var subject)
                    && subject.ValueKind == JsonValueKind.String
                    && subject.GetString() is { } text
                    && text.Contains("/containers/listing-state/blobs/", StringComparison.Ordinal))
                {
                    var name = text[(text.LastIndexOf(Marker, StringComparison.Ordinal) + Marker.Length)..];
                    if (StateDocumentRules.IsStateBlobName(name))
                    {
                        names.Add(name);
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Not an event payload: nothing to replay; the blob is removed by the caller.
        }

        return names;
    }

    private async Task<IReadOnlyList<string>> ReadNamesAsync(string blobName, long? length, CancellationToken cancellationToken)
    {
        if (length is null or > MaxBytes)
        {
            return [];
        }

        var content = await container.GetBlobClient(blobName).DownloadContentAsync(cancellationToken);
        return ParseNames(content.Value.Content.ToString());
    }
}
