using Main.Application.Listings.ChipMatching;
using Main.Application.Results;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Moq;

namespace Main.UnitTests.Application;

/// <summary>FEAT-017 US-2: the chip lookup after a create.</summary>
public sealed class ChipCreateTests : IDisposable
{
    private const string Chip = "981 020-000 123 456";
    private const string Key = "981020000123456";

    private static readonly ChipCounterpartRow _row = new(Guid.NewGuid(), "Found cat - Antakalnis", ListingType.Found, Species.Cat, new DateOnly(2026, 10, 14), "Antakalnis", 54.7, 25.3, null, null);

    private readonly CreateListingFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private Task<OperationResult<Main.Application.Listings.Details.ListingDetailsView>> Run(Main.Application.Listings.Create.CreateListingCommand command) =>
        _fixture.Handler().HandleAsync(command, TestContext.Current.CancellationToken);

    private static Main.Application.Listings.Create.CreateListingCommand Command(string? chip) =>
        CreateListingFixture.Command(ListingType.Lost, photos: 0, chip: chip);

    private void Prepare(int photos = 0)
    {
        _fixture.WithQuota().WithIds(photos).WithTransaction();
        if (photos > 0)
        {
            _fixture.WithProcessedPhotos().WithUploads();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S1")]
    [Trait("AC", "FEAT-017/US-2/S2")]
    public async Task Create_ChipMatchesAnOppositeActiveListing_ReturnsChipMatchFoundTrue()
    {
        Prepare();
        _fixture.ChipQueries.Setup(q => q.FindForRedirectAsync(CreateListingFixture.ListingId, ListingType.Lost, ListingBuilder.AuthorId, Key, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChipCounterpartRows([_row], false));

        var result = await Run(Command(Chip));

        result.Status.ShouldBe(ResultStatus.Created);
        result.Value.ChipMatchFound.ShouldBe(true);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S5")]
    public async Task Create_NoMatch_ReturnsFalse()
    {
        Prepare();

        var result = await Run(Command(Chip));

        result.Value.ChipMatchFound.ShouldBe(false);
        _fixture.ChipQueries.Verify(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), Key, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S6")]
    public async Task Create_NoChip_NoLookupAndFalse()
    {
        Prepare();

        var result = await Run(Command(null));

        result.Value.ChipMatchFound.ShouldBe(false);
        _fixture.ChipQueries.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S5")]
    public async Task Create_ShortChip_NoLookup()
    {
        Prepare();

        var result = await Run(Command("12345678"));

        result.Value.ChipMatchFound.ShouldBe(false);
        result.Value.HasChip.ShouldBeTrue();
        _fixture.ChipQueries.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S8")]
    public async Task Create_LookupThrows_StillCreated_FoundFalse_LogsNoChip()
    {
        Prepare();
        _fixture.ChipQueries.Setup(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException(Key));

        var result = await Run(Command(Chip));

        result.Status.ShouldBe(ResultStatus.Created);
        result.Value.ChipMatchFound.ShouldBe(false);
        var log = _fixture.ChipLogger.Collector.GetSnapshot().ShouldHaveSingleItem();
        log.Id.Id.ShouldBe(8772);
        log.Message.ShouldNotContain(Key);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S8")]
    public async Task Create_UncertainCommit_ReturnsFalse()
    {
        _fixture.WithQuota().WithIds(0).WithTransaction(saveFailure: new TimeoutException("connection lost"));
        _fixture.ListingStored = true;

        var result = await Run(Command(Chip));

        result.Status.ShouldBe(ResultStatus.Created);
        result.Value.ChipMatchFound.ShouldBe(false);
        _fixture.ChipQueries.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S7")]
    public async Task Create_Invalid_NoLookup()
    {
        var result = await Run(Command("98102000012345!"));

        result.Status.ShouldBe(ResultStatus.Invalid);
        _fixture.ChipQueries.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S8")]
    public async Task Create_SlowLookup_IsCutAfterThreeSecondsAndCountsAsNoMatch()
    {
        Prepare();
        _fixture.ChipQueries.Setup(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns<Guid, ListingType, Guid, string, int, CancellationToken>(async (_, _, _, _, _, token) =>
            {
                _fixture.Time.Advance(TimeSpan.FromSeconds(4));
                await Task.Delay(Timeout.Infinite, token);
                return ChipCounterpartRows.Empty;
            });

        var result = await Run(Command(Chip));

        result.Status.ShouldBe(ResultStatus.Created);
        result.Value.ChipMatchFound.ShouldBe(false);
    }
}

/// <summary>FEAT-017 US-3: the chip lookup after an edit, and the fan-out for the old chip.</summary>
public sealed class ChipEditTests : IDisposable
{
    private const string OldChip = "981020000123456";
    private const string NewChip = "981 020 000 999 999";
    private const string NewKey = "981020000999999";

    private static readonly ChipCounterpartRow _row = new(Guid.NewGuid(), "Found cat - Antakalnis", ListingType.Found, Species.Cat, new DateOnly(2026, 10, 14), "Antakalnis", 54.7, 25.3, null, null);

    private readonly ManageListingFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private Task<OperationResult<Main.Application.Listings.Details.ListingDetailsView>> Run(Main.Application.Listings.Edit.EditListingCommand command) =>
        _fixture.EditHandler().HandleAsync(command, TestContext.Current.CancellationToken);

    private Listing Prepare(string? storedChip)
    {
        var stored = ManageListingFixture.StoredListing(ListingType.Lost, photos: 0, chip: storedChip);
        _fixture.WithRow(stored).WithTransaction(stored).WithChecksPassing();
        return stored;
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-3/S1")]
    public async Task Edit_ChipAdded_LooksUpAndReturnsTrue()
    {
        Prepare(null);
        _fixture.ChipQueries.Setup(q => q.FindForRedirectAsync(ListingBuilder.ListingId, ListingType.Lost, ListingBuilder.AuthorId, NewKey, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChipCounterpartRows([_row], false));

        var result = await Run(ManageListingFixture.Edit(chip: NewChip, type: ListingType.Lost));

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.ChipMatchFound.ShouldBe(true);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-3/S2")]
    public async Task Edit_OnlyTitleChanged_NoLookup_FoundFalse()
    {
        Prepare(OldChip);

        var result = await Run(ManageListingFixture.Edit(chip: "981 020 000 123 456", type: ListingType.Lost));

        result.Value.ChipMatchFound.ShouldBe(false);
        _fixture.ChipQueries.Verify(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        _fixture.ChipQueries.Verify(q => q.GetFanOutIdsAsync(It.IsAny<string>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        _fixture.Bumped.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-3/S3")]
    public async Task Edit_ChipChangedToNoMatch_False()
    {
        Prepare(OldChip);

        var result = await Run(ManageListingFixture.Edit(chip: NewChip, type: ListingType.Lost));

        result.Value.ChipMatchFound.ShouldBe(false);
        _fixture.ChipQueries.Verify(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), NewKey, 1, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-3/S4")]
    public async Task Edit_ChipCleared_NoLookup_False()
    {
        Prepare(OldChip);

        var result = await Run(ManageListingFixture.Edit(chip: null, type: ListingType.Lost));

        result.Value.ChipMatchFound.ShouldBe(false);
        _fixture.ChipQueries.Verify(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-3/S5")]
    [Trait("AC", "FEAT-017/US-7/S1")]
    public async Task Edit_NotTheAuthor_NotFound_NoLookup()
    {
        var stored = ManageListingFixture.StoredListing(ListingType.Lost, photos: 0, authorId: Guid.NewGuid(), chip: OldChip);
        _fixture.WithRow(stored);

        var result = await Run(ManageListingFixture.Edit(chip: NewChip, type: ListingType.Lost));

        result.Status.ShouldBe(ResultStatus.NotFound);
        _fixture.ChipQueries.VerifyNoOtherCalls();
    }
}
