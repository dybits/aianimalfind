using Main.Application.Abstractions;
using Main.Application.Listings.Delete;
using Main.Application.MatchEmails;
using Main.Application.Results;
using Main.Domain.Authors;
using Main.UnitTests.Features;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Application.MatchEmails;

/// <summary>The e-mail preference handlers (FEAT-025 US-3) and the ledger delete with the listing (T3).</summary>
public sealed class EmailPreferencesHandlerTests
{
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000aa");
    private static readonly FakeTimeProvider _time = new(MatchWorld.Start);

    private readonly Mock<IAuthorDirectory> _authors = new(MockBehavior.Strict);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Get_NoRow_ReturnsTheDefaults_AndWritesNothing()
    {
        _authors.Setup(a => a.GetPreferencesAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(AuthorPreferences.Default);
        var handler = new GetEmailPreferencesHandler(_authors.Object, _time, new FakeLogger<GetEmailPreferencesHandler>());

        var result = await handler.HandleAsync(_user, true, Ct);

        result.Value.ShouldBe(new EmailPreferences(true, true));
        _authors.Verify(a => a.SyncEmailVerifiedAsync(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Get_ExistingRow_ReturnsTheChoice_AndSyncsTheVerifiedClaim()
    {
        _authors.Setup(a => a.GetPreferencesAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(new AuthorPreferences(true, false, false));
        _authors.Setup(a => a.SyncEmailVerifiedAsync(_user, true, _time.GetUtcNow(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var handler = new GetEmailPreferencesHandler(_authors.Object, _time, new FakeLogger<GetEmailPreferencesHandler>());

        var result = await handler.HandleAsync(_user, true, Ct);

        result.Value.AiMatchEmails.ShouldBeFalse();
        result.Value.ChipMatchEmailsAlwaysOn.ShouldBeTrue();
        _authors.VerifyAll();
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Get_ErasedAccount_Is401AccountDeleted()
    {
        _authors.Setup(a => a.GetPreferencesAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(new AuthorPreferences(true, true, true));
        var handler = new GetEmailPreferencesHandler(_authors.Object, _time, new FakeLogger<GetEmailPreferencesHandler>());

        var result = await handler.HandleAsync(_user, true, Ct);

        result.Status.ShouldBe(ResultStatus.Unauthorized);
        result.Code.ShouldBe(ResultCodes.AccountDeleted);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Get_DatabaseFails_Is503()
    {
        _authors.Setup(a => a.GetPreferencesAsync(_user, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("boom"));
        var handler = new GetEmailPreferencesHandler(_authors.Object, _time, new FakeLogger<GetEmailPreferencesHandler>());

        var result = await handler.HandleAsync(_user, true, Ct);

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.DatabaseUnavailable);
    }

    private SetEmailPreferencesHandler SetHandler(FakeMatchUnitOfWork uow) => new(_authors.Object, uow, _time, new FakeLogger<SetEmailPreferencesHandler>());

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Set_Off_UpsertsOnlyTheCallersRow_AndSaves()
    {
        var uow = new FakeMatchUnitOfWork();
        _authors.Setup(a => a.SetAiMatchEmailsAsync(_user, "a@example.com", true, false, _time.GetUtcNow(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await SetHandler(uow).HandleAsync(new SetEmailPreferencesCommand(_user, "a@example.com", true, false), Ct);

        result.Value.AiMatchEmails.ShouldBeFalse();
        uow.Saves.ShouldBe(1);
        _authors.VerifyAll();
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Set_SameValueTwice_IsIdempotent()
    {
        var uow = new FakeMatchUnitOfWork();
        _authors.Setup(a => a.SetAiMatchEmailsAsync(_user, It.IsAny<string>(), It.IsAny<bool>(), true, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var command = new SetEmailPreferencesCommand(_user, "a@example.com", false, true);

        var first = await SetHandler(uow).HandleAsync(command, Ct);
        var second = await SetHandler(uow).HandleAsync(command, Ct);

        first.Value.ShouldBe(second.Value);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Set_ErasedAccount_Is401AccountDeleted()
    {
        _authors.Setup(a => a.SetAiMatchEmailsAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AccountErasedException());

        var result = await SetHandler(new FakeMatchUnitOfWork()).HandleAsync(new SetEmailPreferencesCommand(_user, "a@example.com", true, false), Ct);

        result.Status.ShouldBe(ResultStatus.Unauthorized);
        result.Code.ShouldBe(ResultCodes.AccountDeleted);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Set_LockBusy_IsTryAgain()
    {
        var uow = new FakeMatchUnitOfWork { LockGranted = false };

        var result = await SetHandler(uow).HandleAsync(new SetEmailPreferencesCommand(_user, "a@example.com", true, false), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.TryAgain);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public void Command_ToString_IsRedacted() =>
        new SetEmailPreferencesCommand(_user, "a@example.com", true, false).ToString().ShouldNotContain("example");

    [Fact]
    [Trait("AC", "FEAT-025/BR-8")]
    public async Task DeleteListing_RemovesTheLedgerRowsOfTheListing()
    {
        var fixture = new ManageListingFixture();
        var stored = ManageListingFixture.StoredListing(photos: 1);
        fixture.WithTransaction(stored).WithDeletes();
        var ledger = new Mock<IMatchNoticeStore>(MockBehavior.Strict);
        ledger.Setup(l => l.DeleteForListingAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(2);
        var handler = new DeleteListingHandler(
            fixture.UnitOfWork.Object, fixture.Listings.Object, fixture.Lifecycle.Object, fixture.Store.Object, fixture.Outbox.Object, fixture.Signal.Object, fixture.FanOut(), fixture.Time, new FakeLogger<DeleteListingHandler>(), ledger.Object);

        var result = await handler.HandleAsync(new DeleteListingCommand(ListingBuilder.AuthorId, ListingBuilder.ListingId), Ct);

        result.IsSuccess.ShouldBeTrue();
        ledger.Verify(l => l.DeleteForListingAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>()), Times.Once);
        fixture.Dispose();
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task Get_WhenTheAddressJustBecameVerified_SignalsThePlanner()
    {
        var signal = new Mock<IMatchMailSignal>(MockBehavior.Strict);
        signal.Setup(s => s.Notify());
        _authors.Setup(a => a.GetPreferencesAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(new AuthorPreferences(true, false, true));
        _authors.Setup(a => a.SyncEmailVerifiedAsync(_user, true, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await new GetEmailPreferencesHandler(_authors.Object, _time, new FakeLogger<GetEmailPreferencesHandler>(), signal.Object).HandleAsync(_user, true, Ct);

        signal.Verify(s => s.Notify(), Times.Once);
    }
}
