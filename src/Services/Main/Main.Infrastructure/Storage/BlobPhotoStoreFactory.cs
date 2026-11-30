using System.Diagnostics.CodeAnalysis;
using Azure.Core;
using Azure.Storage.Blobs;
using Main.Infrastructure.Identity;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Main.Infrastructure.Storage;

/// <summary>Builds the Blob client of the photo store: the ADR-0008 credential chain, three retries, a 30 s network timeout.</summary>
internal static class BlobPhotoStoreFactory
{
    /// <summary>The retries of a failed call before it is reported (the SDK's exponential back-off).</summary>
    public const int MaxRetries = 3;

    /// <summary>The time a single network call may take.</summary>
    public static readonly TimeSpan NetworkTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The client options: bounded retries and timeout, so a storage outage fails fast instead of holding the request.</summary>
    public static BlobClientOptions ClientOptions() => new()
    {
        Retry =
        {
            Mode = RetryMode.Exponential,
            MaxRetries = MaxRetries,
            NetworkTimeout = NetworkTimeout,
        },
    };

    /// <summary>Creates the writer of the listing state documents. The client does not connect or sign in until the first call.</summary>
    [ExcludeFromCodeCoverage(Justification = "Constructs the SDK client with the credential chain; verified by the manual session.")]
    public static BlobListingStateWriter CreateListingStateWriter(StorageOptions storage, IHostEnvironment environment)
    {
        var service = new BlobServiceClient(new Uri(storage.BlobEndpoint!, UriKind.Absolute), AzureCredentialFactory.Create(environment), ClientOptions());
        return new BlobListingStateWriter(service.GetBlobContainerClient(storage.ListingStateContainer));
    }

    /// <summary>Creates the reader of the AI result documents. The client does not connect or sign in until the first call.</summary>
    [ExcludeFromCodeCoverage(Justification = "Constructs the SDK client with the credential chain; verified by the manual session.")]
    public static BlobAiResultsReader CreateAiResultsReader(StorageOptions storage, IHostEnvironment environment, TimeProvider time, ILogger<BlobAiResultsReader> logger)
    {
        var service = new BlobServiceClient(new Uri(storage.BlobEndpoint!, UriKind.Absolute), AzureCredentialFactory.Create(environment), ClientOptions());
        return new BlobAiResultsReader(service.GetBlobContainerClient(storage.AiResultsContainer), time, logger);
    }

    /// <summary>Creates the lister of the AI result documents (FEAT-025). The client does not connect or sign in until the first call.</summary>
    [ExcludeFromCodeCoverage(Justification = "Constructs the SDK client with the credential chain; verified by the manual session.")]
    public static Main.Infrastructure.MatchEmails.BlobAiResultsChangeFeed CreateAiResultsChangeFeed(StorageOptions storage, IHostEnvironment environment, ILogger<Main.Infrastructure.MatchEmails.BlobAiResultsChangeFeed> logger)
    {
        var service = new BlobServiceClient(new Uri(storage.BlobEndpoint!, UriKind.Absolute), AzureCredentialFactory.Create(environment), ClientOptions());
        return new Main.Infrastructure.MatchEmails.BlobAiResultsChangeFeed(service.GetBlobContainerClient(storage.AiResultsContainer), logger);
    }

    /// <summary>Creates the store. The client does not connect or sign in until the first call.</summary>
    [ExcludeFromCodeCoverage(Justification = "Constructs the SDK client with the credential chain; verified by the manual session MA.")]
    public static BlobPhotoStore Create(StorageOptions storage, IHostEnvironment environment)
    {
        var service = new BlobServiceClient(new Uri(storage.BlobEndpoint!, UriKind.Absolute), AzureCredentialFactory.Create(environment), ClientOptions());
        return new BlobPhotoStore(service.GetBlobContainerClient(storage.PhotosContainer));
    }
}
