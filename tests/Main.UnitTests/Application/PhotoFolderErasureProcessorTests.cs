using Main.Application.Abstractions;
using Main.Application.Erasure;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Main.UnitTests.Application;

public sealed class PhotoFolderErasureProcessorTests
{
    private static readonly Guid _listing = Guid.Parse("11111111-0000-0000-0000-000000000001");

    private readonly Mock<IPhotoStore> _photos = new(MockBehavior.Strict);
    private readonly Mock<IPhotoFolderErasureStore> _pending = new(MockBehavior.Strict);
    private readonly FakeLogger<PhotoFolderErasureProcessor> _logger = new();

    private PhotoFolderErasureProcessor Processor() => new(_photos.Object, _pending.Object, _logger);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task TryErase_DeletesTheFolderThenTheRow()
    {
        var journal = new List<string>();
        _photos.Setup(p => p.DeleteListingFolderAsync(_listing, It.IsAny<CancellationToken>())).Returns(() =>
        {
            journal.Add("folder");
            return Task.CompletedTask;
        });
        _pending.Setup(p => p.RemoveAsync(_listing, It.IsAny<CancellationToken>())).Returns(() =>
        {
            journal.Add("row");
            return Task.CompletedTask;
        });

        (await Processor().TryEraseAsync(_listing, Ct)).ShouldBeTrue();

        journal.ShouldBe(["folder", "row"]);
        _logger.Collector.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task TryErase_FolderDeleteFails_KeepsTheRow_ReturnsFalse_AndLogsOnlyTheIdAndExceptionType()
    {
        _photos.Setup(p => p.DeleteListingFolderAsync(_listing, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PhotoStoreUnavailableException("https://account.blob.core.windows.net/photos secret"));

        (await Processor().TryEraseAsync(_listing, Ct)).ShouldBeFalse();

        _pending.Verify(p => p.RemoveAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        var log = _logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        log.Id.Id.ShouldBe(8702);
        log.Message.ShouldContain(_listing.ToString());
        log.Message.ShouldContain(nameof(PhotoStoreUnavailableException));
        log.Message.ShouldNotContain("windows.net");
        log.Exception.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task TryErase_RowRemovalFails_ReturnsFalse_SoTheIdempotentDeleteRepeats()
    {
        _photos.Setup(p => p.DeleteListingFolderAsync(_listing, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _pending.Setup(p => p.RemoveAsync(_listing, It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());

        (await Processor().TryEraseAsync(_listing, Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task TryErase_Cancelled_IsNotSwallowed()
    {
        _photos.Setup(p => p.DeleteListingFolderAsync(_listing, It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());

        await Should.ThrowAsync<OperationCanceledException>(() => Processor().TryEraseAsync(_listing, Ct));
    }
}
