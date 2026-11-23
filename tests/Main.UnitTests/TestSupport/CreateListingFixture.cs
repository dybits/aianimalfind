using System.Diagnostics.Metrics;
using Main.Application.Abstractions;
using Main.Application.Listings;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Create;
using Main.Application.Observability;
using Main.Application.Photos;
using Main.Domain.Listings;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.TestSupport;

/// <summary>A meter factory for tests: creates real meters, so a collector can listen to them.</summary>
internal sealed class TestMeterFactory : IMeterFactory
{
    private readonly List<Meter> _meters = [];

    public Meter Create(MeterOptions options)
    {
        var meter = new Meter(options.Name, options.Version, options.Tags, scope: this);
        _meters.Add(meter);
        return meter;
    }

    public void Dispose()
    {
        foreach (var meter in _meters)
        {
            meter.Dispose();
        }
    }
}

/// <summary>
/// The create-listing use case with strict collaborators: every call the handler makes must be expected, so a test states exactly
/// what happens (and what must not happen, for example that no photo is processed when a cap is reached).
/// </summary>
internal sealed class CreateListingFixture : IDisposable
{
    public static readonly Guid ListingId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    public Mock<IQuotaCounter> Quota { get; } = new(MockBehavior.Strict);

    public Mock<IImageProcessor> Images { get; } = new(MockBehavior.Strict);

    public Mock<IPhotoStore> Store { get; } = new(MockBehavior.Strict);

    public Mock<IUnitOfWork> UnitOfWork { get; } = new(MockBehavior.Strict);

    public Mock<IListingRepository> Listings { get; } = new(MockBehavior.Strict);

    public Mock<IAuthorDirectory> Authors { get; } = new(MockBehavior.Strict);

    public Mock<IOutbox> Outbox { get; } = new(MockBehavior.Strict);

    public Mock<ISequentialIdGenerator> Ids { get; } = new(MockBehavior.Strict);

    public FakeTimeProvider Time { get; } = new(ListingBuilder.Now);

    public ListingsOptions Options { get; } = new();

    public FakeLogger<CreateListingHandler> Logger { get; } = new();

    public TestMeterFactory Meters { get; } = new();

    public List<Listing> Added { get; } = [];

    /// <summary>The listing ids of the <c>ListingStateChangedV1</c> rows written, in order.</summary>
    public List<Guid> OutboxRows { get; } = [];

    public Mock<IListingStateSignal> Signal { get; } = new();

    /// <summary>The chip lookup collaborator; by default no match.</summary>
    public Mock<IChipMatchQueries> ChipQueries { get; } = new();

    public FakeLogger<ChipMatchStep> ChipLogger { get; } = new();

    private MainMetrics? _metrics;

    /// <summary>One instance per fixture: a second one would create a second meter and double every measurement.</summary>
    private MainMetrics Metrics => _metrics ??= new MainMetrics(Meters);

    public CreateListingFixture()
    {
        ChipQueries.Setup(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ChipCounterpartRows.Empty);
        // The header check passes unless a test says otherwise; rejections are set up on ProcessAsync (or on CheckAsync for the all-first rule).
        Images.Setup(i => i.CheckAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync((RejectedImage?)null);
    }

    public int Transactions { get; private set; }

    public int Commits { get; private set; }

    /// <summary>What the existence check answers after a failed commit (null: the check itself fails).</summary>
    public bool? ListingStored { get; set; } = false;

    public CreateListingHandler Handler() => new(
        new CreateListingValidator(Time, Microsoft.Extensions.Options.Options.Create(Options)),
        Quota.Object,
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
        new ChipMatchStep(ChipQueries.Object, Microsoft.Extensions.Options.Options.Create(new ChipMatchingOptions()), Metrics, ChipLogger),
        Metrics,
        Logger);

    public void Dispose() => Meters.Dispose();

    /// <summary>Quota answers: the same snapshot for the cheap pre-check and the check under the lock.</summary>
    public CreateListingFixture WithQuota(int createdInWindow = 0, DateTimeOffset? oldest = null, int active = 0)
    {
        Quota.Setup(q => q.GetAsync(ListingBuilder.AuthorId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingQuota(createdInWindow, oldest, active));
        return this;
    }

    /// <summary>Ids come in a fixed order: the listing first, then one per photo.</summary>
    public CreateListingFixture WithIds(int photos)
    {
        var sequence = Ids.SetupSequence(i => i.NewId()).Returns(ListingId);
        for (var number = 1; number <= photos; number++)
        {
            sequence = sequence.Returns(PhotoId(number));
        }

        return this;
    }

    /// <summary>
    /// Like the retry strategy of the real unit of work: when the first attempt fails with <see cref="TransientFault"/>, the operation runs
    /// again from the start. The first save throws, the second succeeds.
    /// </summary>
    public CreateListingFixture WithRetryingTransaction()
    {
        WithTransaction();
        var saves = 0;
        UnitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(() => ++saves == 1 ? Task.FromException(new TransientFault()) : Task.CompletedTask);
        UnitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                Transactions++;
                bool done;
                try
                {
                    done = await operation(token);
                }
                catch (TransientFault)
                {
                    Added.Clear();
                    OutboxRows.Clear();
                    Transactions++;
                    done = await operation(token);
                }

                if (done)
                {
                    Commits++;
                }
            });
        return this;
    }

    /// <summary>A stand-in for a transient database fault.</summary>
    public sealed class TransientFault : Exception;

    public static Guid PhotoId(int number) => new($"bbbbbbbb-0000-0000-0000-{number:D12}");

    /// <summary>Every file is accepted and becomes a small processed image.</summary>
    public CreateListingFixture WithProcessedPhotos()
    {
        Images.Setup(i => i.ProcessAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessedImage(new byte[300], new byte[30], 1600, 1200));
        return this;
    }

    public CreateListingFixture WithUploads()
    {
        Store.Setup(s => s.UploadAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<PhotoSize>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return this;
    }

    public CreateListingFixture WithDeletes()
    {
        Store.Setup(s => s.DeleteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return this;
    }

    /// <summary>The unit of work runs the operation once; <paramref name="lockGranted"/> is the answer of the quota lock.</summary>
    public CreateListingFixture WithTransaction(bool lockGranted = true, Exception? saveFailure = null)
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
        if (saveFailure is null)
        {
            UnitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        }
        else
        {
            UnitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(saveFailure);
        }

        Authors.Setup(a => a.UpsertAsync(ListingBuilder.AuthorId, It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        Listings.Setup(l => l.Add(It.IsAny<Listing>())).Callback<Listing>(Added.Add);
        Listings.Setup(l => l.ExistsAsync(ListingId, It.IsAny<CancellationToken>()))
            .Returns<Guid, CancellationToken>((_, _) => ListingStored is { } stored ? Task.FromResult(stored) : Task.FromException<bool>(new TimeoutException("db.internal")));
        Outbox.Setup(o => o.AddListingStateChanged(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>()))
            .Callback<Guid, DateTimeOffset>((listingId, _) => OutboxRows.Add(listingId));
        return this;
    }

    public static PhotoUpload Upload(int length = 2_000_000) => new(length, () => new MemoryStream(new byte[16]));

    public static CreateListingCommand Command(
        ListingType type = ListingType.Found,
        int photos = 2,
        string email = "anna@example.com",
        bool sightingOnly = false,
        DateOnly? occurredOn = null,
        WhereNowKind? whereNow = null,
        string? whereNowName = null,
        string? chip = null) =>
        new(
            ListingBuilder.AuthorId,
            email,
            type,
            Species.Cat,
            occurredOn ?? new DateOnly(2026, 10, 14),
            "Vilnius, Antakalnis",
            54.7234,
            25.3321,
            500,
            "Friendly grey cat",
            "Domestic shorthair",
            "Grey",
            AnimalSize.Small,
            chip,
            CollarInfo.Unknown,
            sightingOnly,
            [.. Enumerable.Range(0, photos).Select(_ => Upload())],
            WhereNow: whereNow ?? (type == ListingType.Found && !sightingOnly ? WhereNowKind.WithFinder : null),
            WhereNowName: whereNowName);
}
