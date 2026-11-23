using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.Listings;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Create;
using Main.Application.Listings.Edit;
using Main.Application.Observability;
using Main.Application.Photos;
using Main.Domain.Listings;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.TestSupport;

/// <summary>
/// The collaborators of the edit, close, reopen and delete use cases, all strict: every call a handler makes must be expected, so a test
/// states exactly what happens and what must not happen. The unit of work runs the operation once (or, for the retry case, twice).
/// </summary>
internal sealed class ManageListingFixture : IDisposable
{
    public static readonly byte[] Version = [0, 0, 0, 0, 0, 0, 7, 209];

    public Mock<IListingQueries> Queries { get; } = new(MockBehavior.Strict);

    public Mock<IImageProcessor> Images { get; } = new(MockBehavior.Strict);

    public Mock<IPhotoStore> Store { get; } = new(MockBehavior.Strict);

    public Mock<IUnitOfWork> UnitOfWork { get; } = new(MockBehavior.Strict);

    public Mock<IListingRepository> Listings { get; } = new(MockBehavior.Strict);

    public Mock<IAuthorDirectory> Authors { get; } = new(MockBehavior.Strict);

    public Mock<IOutbox> Outbox { get; } = new(MockBehavior.Strict);

    public Mock<ISequentialIdGenerator> Ids { get; } = new(MockBehavior.Strict);

    public Mock<IQuotaCounter> Quota { get; } = new(MockBehavior.Strict);

    /// <summary>The contact request lifecycle hook (FEAT-011); loose, so the older tests need not know about it. Tests about the hook set it up and verify it.</summary>
    public Mock<IContactRequestLifecycle> Lifecycle { get; } = new();

    public FakeTimeProvider Time { get; } = new(ListingBuilder.Now);

    public ListingsOptions Options { get; } = new();

    public FakeLogger<EditListingHandler> EditLogger { get; } = new();

    public TestMeterFactory Meters { get; } = new();

    /// <summary>Everything that happened to the store and the database, in order ("save", "delete:{photo}", "upload").</summary>
    public List<string> Journal { get; } = [];

    /// <summary>The listing ids of the <c>ListingStateChangedV1</c> rows written, in order.</summary>
    public List<Guid> OutboxRows { get; } = [];

    public Mock<IListingStateSignal> Signal { get; } = new();

    /// <summary>The chip collaborators; by default no match and no counterparts.</summary>
    public Mock<IChipMatchQueries> ChipQueries { get; } = new();

    public Mock<IAiSignals> AiSignals { get; } = new();

    /// <summary>The listing ids whose signal version was bumped, in order.</summary>
    public List<Guid> Bumped { get; } = [];

    public FakeLogger<ChipMatchStep> ChipLogger { get; } = new();

    public FakeLogger<ChipFanOut> FanOutLogger { get; } = new();

    public ManageListingFixture()
    {
        ChipQueries.Setup(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ChipCounterpartRows.Empty);
        ChipQueries.Setup(q => q.GetFanOutIdsAsync(It.IsAny<string>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        AiSignals.Setup(s => s.BumpAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, DateTimeOffset, CancellationToken>((id, _, _) => Bumped.Add(id))
            .Returns(Task.CompletedTask);
    }

    private MainMetrics? _metrics;

    /// <summary>One instance per fixture: a second one would create a second meter and double every measurement.</summary>
    public MainMetrics Metrics => _metrics ??= new MainMetrics(Meters);

    public ChipMatchStep ChipStep() => new(ChipQueries.Object, Microsoft.Extensions.Options.Options.Create(new ChipMatchingOptions()), Metrics, ChipLogger);

    public ChipFanOut FanOut() => new(ChipQueries.Object, Outbox.Object, AiSignals.Object, Microsoft.Extensions.Options.Options.Create(new ChipMatchingOptions()), Metrics, FanOutLogger);

    public int Transactions { get; private set; }

    public int Commits { get; private set; }

    public void Dispose()
    {
        Meters.Dispose();
    }

    public EditListingHandler EditHandler() => new(
        new EditListingValidator(Time, Microsoft.Extensions.Options.Options.Create(Options)),
        Queries.Object,
        Images.Object,
        Store.Object,
        UnitOfWork.Object,
        Listings.Object,
        Authors.Object,
        Outbox.Object,
        Signal.Object,
        Ids.Object,
        Time,
        Microsoft.Extensions.Options.Options.Create(Options),
        ChipStep(),
        FanOut(),
        Metrics,
        EditLogger);

    public static Listing StoredListing(ListingType type = ListingType.Found, int photos = 2, Guid? authorId = null, string? chip = null)
    {
        var listing = Listing.Create(ListingBuilder.New(type, photos, chip: chip), ListingBuilder.Now);
        typeof(Listing).GetProperty(nameof(Listing.Version))!.SetValue(listing, Version);
        if (authorId is not null)
        {
            typeof(Listing).GetProperty(nameof(Listing.AuthorId))!.SetValue(listing, authorId.Value);
        }

        return listing;
    }

    public static PublicListingRow RowOf(Listing listing) => new(
        listing.Id,
        listing.AuthorId,
        listing.Type,
        listing.Species,
        listing.Status,
        listing.IsDeleted,
        listing.Title,
        listing.AreaText,
        listing.PublicLocation.Latitude,
        listing.PublicLocation.Longitude,
        listing.RadiusMetres,
        listing.OccurredOn,
        listing.Description,
        listing.Breed,
        listing.Colour,
        listing.Size,
        listing.Collar,
        listing.ChipNumber is not null,
        listing.SightingOnly,
        listing.CreatedAt,
        listing.UpdatedAt,
        [.. listing.Photos.Select(photo => new PhotoRef(photo.Id, photo.Position))],
        listing.WhereNow,
        listing.WhereNowName);

    /// <summary>The cheap pre-check read of the edit use case.</summary>
    public ManageListingFixture WithRow(Listing listing)
    {
        Queries.Setup(q => q.GetPublicAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(RowOf(listing));
        return this;
    }

    /// <summary>The unit of work loads this aggregate; the operation runs once, <paramref name="saveFailure"/> is thrown by the save.</summary>
    public ManageListingFixture WithTransaction(Listing? stored, Exception? saveFailure = null, bool lockGranted = true)
    {
        UnitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                Transactions++;
                if (await operation(token))
                {
                    Commits++;
                }
            });
        UnitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(ListingBuilder.AuthorId, It.IsAny<CancellationToken>())).ReturnsAsync(lockGranted);
        UnitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Journal.Add("save");
                return saveFailure is null ? Task.CompletedTask : Task.FromException(saveFailure);
            });
        Listings.Setup(l => l.GetForUpdateAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(stored);
        Authors.Setup(a => a.UpsertAsync(ListingBuilder.AuthorId, It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        Outbox.Setup(o => o.AddListingStateChanged(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>()))
            .Callback<Guid, DateTimeOffset>((listingId, _) => OutboxRows.Add(listingId));
        return this;
    }

    /// <summary>
    /// The commit succeeds but its answer is lost, so the execution strategy runs the operation again: the first run loads
    /// <paramref name="firstLoad"/>, the second <paramref name="secondLoad"/> (what the database holds after the commit).
    /// </summary>
    public ManageListingFixture WithLostCommitAnswer(Listing? firstLoad, Listing? secondLoad)
    {
        WithTransaction(firstLoad);
        Listings.SetupSequence(l => l.GetForUpdateAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(firstLoad)
            .ReturnsAsync(secondLoad);
        UnitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                Transactions++;
                if (await operation(token))
                {
                    Commits++;
                }

                Transactions++;
                if (await operation(token))
                {
                    Commits++;
                }
            });
        return this;
    }

    public ManageListingFixture WithChecksPassing()
    {
        Images.Setup(i => i.CheckAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync((RejectedImage?)null);
        Images.Setup(i => i.ProcessAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessedImage(new byte[300], new byte[30], 1600, 1200));
        Store.Setup(s => s.UploadAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<PhotoSize>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Journal.Add("upload");
                return Task.CompletedTask;
            });
        return this;
    }

    public ManageListingFixture WithDeletes()
    {
        Store.Setup(s => s.DeleteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns<Guid, Guid, CancellationToken>((_, photoId, _) =>
            {
                Journal.Add($"delete:{photoId}");
                return Task.CompletedTask;
            });
        return this;
    }

    /// <summary>The ids of the new photos of an edit: one per file.</summary>
    public ManageListingFixture WithNewIds(params Guid[] ids)
    {
        var sequence = Ids.SetupSequence(i => i.NewId());
        foreach (var id in ids)
        {
            sequence = sequence.Returns(id);
        }

        return this;
    }

    public static PhotoUpload Upload(int length = 2_000_000) => new(length, () => new MemoryStream(new byte[16]));

    public static EditListingCommand Edit(
        Guid? userId = null,
        int newPhotos = 0,
        IReadOnlyList<Guid>? remove = null,
        byte[]? version = null,
        string? description = "Updated text",
        WhereNowKind? whereNow = WhereNowKind.WithFinder,
        string? whereNowName = null,
        bool sightingOnly = false,
        string? chip = null,
        ListingType type = ListingType.Found) =>
        new(
            userId ?? ListingBuilder.AuthorId,
            "anna@example.com",
            ListingBuilder.ListingId,
            version ?? Version,
            new DateOnly(2026, 10, 14),
            "Vilnius, Zverynas",
            54.7234,
            25.3321,
            600,
            description,
            "Domestic shorthair",
            "Grey",
            AnimalSize.Small,
            chip,
            CollarInfo.Unknown,
            sightingOnly,
            remove ?? [],
            [.. Enumerable.Range(0, newPhotos).Select(_ => Upload())],
            sightingOnly || type != ListingType.Found ? null : whereNow,
            whereNowName);
}
