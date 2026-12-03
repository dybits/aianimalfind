using AIAnimalFind.Email;
using Main.Application.Email;
using Main.Domain.Email;
using Main.Infrastructure.Email;
using Main.Infrastructure.Persistence;
using Main.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Application.Email;

/// <summary>The retention warning e-mail (FEAT-028, US-3): the template, the send-time context, the stamp after the send, the drop reasons and the permanent-failure rule.</summary>
public sealed class RetentionMailTests : IDisposable
{
    private const string Address = "author.private@example.org";

    private static readonly Guid _author = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid _first = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset _now = new(2027, 6, 2, 9, 0, 0, TimeSpan.Zero);

    private readonly Mock<IEmailOutboxStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IEmailAddressLookup> _addresses = new(MockBehavior.Strict);
    private readonly Mock<IRetentionMailContextLookup> _contexts = new(MockBehavior.Strict);
    private readonly Mock<IRetentionNoticeStore> _notices = new(MockBehavior.Strict);
    private readonly Mock<IEmailSender> _sender = new(MockBehavior.Strict);
    private readonly TestMeterFactory _meters = new();
    private readonly FakeLogger<EmailDispatchService> _logger = new();
    private readonly List<EmailMessage> _sent = [];
    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public RetentionMailTests()
    {
        _addresses.Setup(a => a.FindAddressAsync(_author, It.IsAny<CancellationToken>())).ReturnsAsync(Address);
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((message, _) => _sent.Add(message))
            .ReturnsAsync(EmailSendResult.Sent());
        _store.Setup(s => s.CompleteAsync(It.IsAny<long>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _store.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new EmailOutboxSummary(0, null, null));
    }

    public void Dispose()
    {
        _meters.Dispose();
        _db.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DueEmail Row() => new(1, Guid.Parse("55555555-0000-0000-0000-000000000001"), EmailKind.ListingRetentionWarning, _author, null, null, 0, _now, _now.AddMinutes(15));

    private static EmailTemplateRenderer Renderer() => new(Options.Create(new EmailSenderOptions { WebBaseUrl = "https://web.example" }));

    private static RetentionMailListing Listing(int n, string title = "Lost dog - Zirmunai", int day = 9) =>
        new(new Guid($"11111111-0000-0000-0000-{n:D12}"), title, new DateOnly(2027, 6, day));

    private static RetentionMailContext Single(string title = "Lost dog - Zirmunai") => new([Listing(1, title)], 0, [_first], true);

    private static RetentionMailContext Several(int named, int more) =>
        new([.. Enumerable.Range(1, named).Select(n => Listing(n, $"Found cat {n}"))], more, [.. Enumerable.Range(1, named + more).Select(n => new Guid($"11111111-0000-0000-0000-{n:D12}"))], true);

    private async Task RunAsync(RetentionMailContext? context, bool withDependencies = true, bool claim = true)
    {
        _contexts.Setup(c => c.FindAsync(_author, _now, It.IsAny<CancellationToken>())).ReturnsAsync(context);
        _store.Setup(s => s.ClaimDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(claim ? [Row()] : []);
        var service = new EmailDispatchService(
            _store.Object,
            _addresses.Object,
            Mock.Of<IEmailContextLookup>(MockBehavior.Strict),
            Mock.Of<IMatchMailContextLookup>(MockBehavior.Strict),
            Renderer(),
            _sender.Object,
            new EmailSendThrottle(Options.Create(new EmailSendBudgetOptions { MaxPerMinute = 100, MaxPerHour = 100 })),
            Options.Create(new EmailOptions()),
            new FakeTimeProvider(_now),
            new Main.Application.Observability.MainMetrics(_meters),
            _logger,
            withDependencies ? _contexts.Object : null,
            withDependencies ? _notices.Object : null);
        await service.RunPassAsync(Ct);
    }

    // ---- the template ----

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S1")]
    public void SingleListing_SubjectHasTheTitleAndTheDate_TheBodyTheLinkAndTheWayToKeepIt()
    {
        var message = Renderer().Render(Row(), Address, null, null, null, Single());

        message.Subject.ShouldBe("Your listing \"Lost dog - Zirmunai\" will be deleted on 9 June 2027");
        message.To.ShouldBe(Address);
        message.ReplyTo.ShouldBeNull();
        foreach (var body in new[] { message.Text!, message.Html! })
        {
            body.ShouldContain("Lost dog - Zirmunai");
            body.ShouldContain("9 June 2027");
            body.ShouldContain("https://web.example/listings/" + _first.ToString("D"));
            body.ShouldContain("Reopen");
            body.ShouldContain("https://web.example/privacy");
            body.ShouldNotContain("<img");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S2")]
    public void SeveralListings_OneMail_CountInTheSubject_TitlesAndDatesInTheBody_LinkToMyListings()
    {
        var message = Renderer().Render(Row(), Address, null, null, null, Several(named: 3, more: 0));

        message.Subject.ShouldBe("3 of your listings will be deleted soon");
        message.Text!.ShouldContain("\"Found cat 1\" - deleted on 9 June 2027");
        message.Text!.ShouldContain("\"Found cat 3\" - deleted on 9 June 2027");
        message.Text!.ShouldContain("https://web.example/my/listings");
        message.Text!.ShouldNotContain("/listings/11111111");
        message.Text!.ShouldNotContain("and 0 more");
        message.Text!.ShouldNotContain("- and");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S2")]
    public void MoreThanTwentyListings_NamesTwentyAndCountsTheRest()
    {
        var message = Renderer().Render(Row(), Address, null, null, null, Several(named: 20, more: 5));

        message.Subject.ShouldBe("25 of your listings will be deleted soon");
        message.Text!.ShouldContain("and 5 more");
        message.Html!.ShouldContain("and 5 more");
        message.Text!.Split("deleted on", StringSplitOptions.None).Length.ShouldBe(21, "twenty named lines");
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Privacy")]
    public void Mail_NeverContainsCoordinatesChipPhoneOrTheAddress_AndTheTitleIsEncodedAndCleaned()
    {
        var message = Renderer().Render(Row(), Address, null, null, null, Single("<script>x</script> & \"y\"\r\nBcc: evil@example.org"));

        message.Html!.ShouldContain("&lt;script&gt;x&lt;/script&gt;");
        message.Html!.ShouldNotContain("<script>");
        message.Subject.ShouldNotContain("\r");
        message.Subject.ShouldNotContain("\n");
        message.Text!.ShouldNotContain("\r\nBcc:");
        foreach (var body in new[] { message.Text!, message.Html! })
        {
            body.ShouldNotContain("chip", Case.Insensitive);
            body.ShouldNotContain("latitude", Case.Insensitive);
            body.ShouldNotContain("phone", Case.Insensitive);
            body.ShouldNotContain(Address);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S1")]
    public void LongTitle_IsCappedInTheSubject()
    {
        var message = Renderer().Render(Row(), Address, null, null, null, Single(new string('x', 140)));

        message.Subject.ShouldBe($"Your listing \"{new string('x', 80)}\" will be deleted on 9 June 2027");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S1")]
    public void WithoutAContext_RenderingFails_AndTheKindHasNoConstantSubject()
    {
        Should.Throw<ArgumentException>(() => Renderer().Render(Row(), Address, null, null));
        Should.Throw<ArgumentException>(() => Renderer().Render(Row(), Address, null, null, null, new RetentionMailContext([], 0, [], true)));
        Should.Throw<NotSupportedException>(() => EmailTemplateRenderer.SubjectOf(EmailKind.ListingRetentionWarning));
    }

    // ---- the row ----

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S6")]
    public void TheRow_NamesOnlyTheRecipient_NoRequestNoCounterpartNoNotice()
    {
        var item = EmailOutboxItem.CreateRetentionWarning(Guid.NewGuid(), _author, _now);

        item.Kind.ShouldBe(EmailKind.ListingRetentionWarning);
        ((byte)item.Kind).ShouldBe((byte)60);
        item.RecipientUserId.ShouldBe(_author);
        item.CounterpartUserId.ShouldBeNull();
        item.ContactRequestId.ShouldBeNull();
        item.MatchNoticeId.ShouldBeNull();
        Should.Throw<ArgumentException>(() => EmailOutboxItem.CreateRetentionWarning(Guid.Empty, _author, _now));
        Should.Throw<ArgumentException>(() => EmailOutboxItem.CreateRetentionWarning(Guid.NewGuid(), Guid.Empty, _now));
        Should.Throw<ArgumentException>(() => EmailOutboxItem.Create(Guid.NewGuid(), EmailKind.ListingRetentionWarning, _author, null, null, _now));
    }

    // ---- the dispatcher ----

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S1")]
    public async Task Sent_StampsEveryCoveredListingAndDeletesTheRowInOneCall_NoPlainDelete()
    {
        var context = Several(named: 5, more: 0);
        _notices.Setup(n => n.CompleteSentAsync(It.IsAny<DueEmail>(), It.IsAny<IReadOnlyList<Guid>>(), _now, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        using var notices = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.retention.notices");

        await RunAsync(context);

        _sent.ShouldHaveSingleItem().Subject.ShouldBe("5 of your listings will be deleted soon");
        _notices.Verify(n => n.CompleteSentAsync(It.Is<DueEmail>(e => e.Id == 1), It.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(context.AllListingIds)), _now, It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.CompleteAsync(It.IsAny<long>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        notices.GetMeasurementSnapshot().Single().Tags["result"].ShouldBe("sent");
        _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8843).Message.ShouldBe($"Retention notice for author {_author} recorded on 5 listings (Sent).");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S6")]
    public async Task ASecondPassWithNothingLeft_SendsNoSecondMail()
    {
        _notices.Setup(n => n.CompleteSentAsync(It.IsAny<DueEmail>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        await RunAsync(Single());

        await RunAsync(Single(), claim: false);

        _sent.Count.ShouldBe(1);
    }

    [Theory]
    [Trait("AC", "FEAT-028/US-3/S6")]
    [InlineData("listing-ended")]
    [InlineData("unverified")]
    public async Task NothingInTheWindowOrAnUnverifiedAuthor_DropsTheRow_AndSendsNothing(string reason)
    {
        using var dropped = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.emails.dropped");

        await RunAsync(reason == "listing-ended" ? null : new RetentionMailContext([Listing(1)], 0, [_first], Verified: false));

        _sent.ShouldBeEmpty();
        _store.Verify(s => s.CompleteAsync(1, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
        dropped.GetMeasurementSnapshot().Single().Tags["reason"].ShouldBe(reason);
        _notices.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S6")]
    public async Task AnErasedAuthor_DropsTheRow_WithoutReadingTheListings()
    {
        _addresses.Setup(a => a.FindAddressAsync(_author, It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);
        using var dropped = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.emails.dropped");

        await RunAsync(Single());

        _sent.ShouldBeEmpty();
        dropped.GetMeasurementSnapshot().Single().Tags["reason"].ShouldBe("author-erased");
        _contexts.Verify(c => c.FindAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S4")]
    public async Task PermanentFailure_StampsTheListingsAsWarned_ThenMarksTheRowFailed()
    {
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(EmailSendResult.PermanentFailure("invalid-address"));
        _notices.Setup(n => n.MarkFailedAsync(_author, _now, It.IsAny<CancellationToken>())).ReturnsAsync(2);
        _store.Setup(s => s.MarkPermanentlyFailedAsync(1, It.IsAny<DateTimeOffset>(), _now, "invalid-address", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        using var notices = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.retention.notices");

        await RunAsync(Single());

        _notices.Verify(n => n.MarkFailedAsync(_author, _now, It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.MarkPermanentlyFailedAsync(1, It.IsAny<DateTimeOffset>(), _now, "invalid-address", It.IsAny<CancellationToken>()), Times.Once);
        notices.GetMeasurementSnapshot().Single().Tags["result"].ShouldBe("failed");
        _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8843).Message.ShouldBe($"Retention notice for author {_author} recorded on 2 listings (Failed).");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S4")]
    public async Task TemporaryFailure_StampsNothing_TheRowIsRetriedWithTheBackoff()
    {
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(EmailSendResult.TransientFailure("timeout"));
        _store.Setup(s => s.RecordFailureAsync(1, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), "timeout", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await RunAsync(Single());

        _notices.VerifyNoOtherCalls();
        _store.Verify(s => s.RecordFailureAsync(1, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), "timeout", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S4")]
    public async Task ThrottledByTheProvider_StampsNothing_AndPostponesTheRow()
    {
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(EmailSendResult.Throttled(TimeSpan.FromMinutes(2)));
        _store.Setup(s => s.PostponeAsync(1, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await RunAsync(Single());

        _notices.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S4")]
    public async Task AStampThatCannotBeWritten_StillRemovesTheRow_SoNoDuplicateMailIsSent_AndIsLoggedByType()
    {
        _notices.Setup(n => n.CompleteSentAsync(It.IsAny<DueEmail>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("Server=tcp:secret"));

        await RunAsync(Single());

        _store.Verify(s => s.CompleteAsync(1, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
        var record = _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8852);
        record.Message.ShouldBe($"The retention warning for author {_author} could not be recorded as sent (TimeoutException); the e-mail row was removed.");
        record.Message.ShouldNotContain("secret");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S4")]
    public async Task AWarningThatCannotBeBuilt_StampsTheListingsAsWarned_SoTheNextPassDoesNotQueueItAgain_AndLogsAWarningWithIdsOnly()
    {
        _notices.Setup(n => n.MarkFailedAsync(_author, _now, It.IsAny<CancellationToken>())).ReturnsAsync(3);
        _store.Setup(s => s.MarkPermanentlyFailedAsync(1, It.IsAny<DateTimeOffset>(), _now, "invalid-message", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await RunAsync(new RetentionMailContext([], 0, [], true));

        _sent.ShouldBeEmpty();
        _notices.Verify(n => n.MarkFailedAsync(_author, _now, It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.MarkPermanentlyFailedAsync(1, It.IsAny<DateTimeOffset>(), _now, "invalid-message", It.IsAny<CancellationToken>()), Times.Once);
        var warning = _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8853);
        warning.Level.ShouldBe(Microsoft.Extensions.Logging.LogLevel.Warning);
        warning.Message.ShouldBe($"The retention warning for author {_author} could not be built (invalid-message); its listings are stamped as warned.");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S4")]
    public async Task WithoutTheRetentionServices_TheRowFailsAsUnsupported_AndNothingIsStamped()
    {
        _store.Setup(s => s.MarkPermanentlyFailedAsync(1, It.IsAny<DateTimeOffset>(), _now, "unsupported-kind", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await RunAsync(null, withDependencies: false);

        _sent.ShouldBeEmpty();
        _notices.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Privacy")]
    public async Task Logs_CarryIdsAndCountsOnly_NoAddressTitleOrDate()
    {
        _notices.Setup(n => n.CompleteSentAsync(It.IsAny<DueEmail>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await RunAsync(Single("Secret title"));

        foreach (var record in _logger.Collector.GetSnapshot())
        {
            record.Message.ShouldNotContain(Address);
            record.Message.ShouldNotContain("Secret title");
            record.Message.ShouldNotContain("June");
        }
    }

    // ---- the queries ----

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S1")]
    public void Window_SelectsTheAuthorsClosedUnwarnedListingsSoonestFirst_AndNoPrivateColumn()
    {
        var sql = new EfRetentionMailContextLookup(_db).WindowOf(_author, _now.AddDays(7)).ToQueryString();

        sql.ShouldContain("[l].[AuthorId] = @authorId");
        sql.ShouldContain("[l].[Status] = CAST(2 AS tinyint)");
        sql.ShouldContain("[l].[RetentionNoticeAt] IS NULL");
        sql.ShouldContain("[l].[RetentionDueAt] <= @horizon");
        sql.ShouldContain("ORDER BY [l].[RetentionDueAt]");
        sql.ShouldContain("[l].[Title]");
        foreach (var forbidden in new[] { "ChipNumber", "Location", "PublicLocation", "Description", "AreaText", "Breed" })
        {
            sql.ShouldNotContain(forbidden);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S4")]
    public void TheNoticeStoreDeletesTheRowOnlyWhileTheLeaseHolds()
    {
        var sql = new EfRetentionNoticeStore(_db, Mock.Of<Main.Application.Abstractions.IUnitOfWork>()).HeldRow(7, _now).ToQueryString();

        sql.ShouldContain("[e].[Id] = @id");
        sql.ShouldContain("[e].[FailedAt] IS NULL");
        sql.ShouldContain("[e].[LockedUntil] = @leaseUntil");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S1")]
    public void TheNoticeStoreQueries_TranslateToSqlServer()
    {
        var store = new EfRetentionNoticeStore(_db, Mock.Of<Main.Application.Abstractions.IUnitOfWork>());
        Guid[] ids = [_first, Guid.Parse("11111111-0000-0000-0000-000000000002")];

        var byIds = store.ByIds(ids).ToQueryString();
        byIds.ShouldContain("[l].[Id] IN (");

        var window = store.FailedWindow(_author, _now).ToQueryString();
        window.ShouldContain("[l].[AuthorId] = @authorId");
        window.ShouldContain("[l].[Status] = CAST(2 AS tinyint)");
        window.ShouldContain("[l].[RetentionNoticeAt] IS NULL");
        window.ShouldContain("[l].[RetentionDueAt] <= @");
    }
}
