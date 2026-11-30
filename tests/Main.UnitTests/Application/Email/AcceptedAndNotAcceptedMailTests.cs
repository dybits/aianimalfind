using AIAnimalFind.Email;
using Main.Application.Email;
using Main.Domain.Email;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Application.Email;

/// <summary>
/// The accepted and not-accepted mails through the dispatcher with the real renderer (FEAT-011 T27, US-2, BR-7, BR-9): each person gets
/// the other one's address and nobody else's; a decline, an expiry and a cancellation produce the very same text; the neutral mail has no
/// listing data.
/// </summary>
public sealed class AcceptedAndNotAcceptedMailTests : IDisposable
{
    private const string AuthorAddress = "author.private@example.org";
    private const string RequesterAddress = "requester.private@example.org";
    private const string Title = "Lost grey cat - Zirmunai";

    private static readonly Guid _author = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid _requester = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    private static readonly Guid _request = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset _now = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);

    private readonly Mock<IEmailOutboxStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IEmailAddressLookup> _addresses = new(MockBehavior.Strict);
    private readonly Mock<IEmailContextLookup> _contexts = new(MockBehavior.Strict);
    private readonly Mock<IEmailSender> _sender = new(MockBehavior.Strict);
    private readonly TestMeterFactory _meters = new();
    private readonly List<EmailMessage> _sent = [];
    private readonly EmailOptions _options = new();
    private readonly EmailSendBudgetOptions _budget = new() { MaxPerMinute = 100, MaxPerHour = 100 };

    public AcceptedAndNotAcceptedMailTests()
    {
        _addresses.Setup(a => a.FindAddressAsync(_author, It.IsAny<CancellationToken>())).ReturnsAsync(AuthorAddress);
        _addresses.Setup(a => a.FindAddressAsync(_requester, It.IsAny<CancellationToken>())).ReturnsAsync(RequesterAddress);
        _addresses.Setup(a => a.AreAllLiveAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _contexts.Setup(c => c.FindAsync(_request, It.IsAny<EmailKind>(), It.IsAny<CancellationToken>())).ReturnsAsync(new EmailContext(Title, _now.AddDays(7)));
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((message, _) => _sent.Add(message))
            .ReturnsAsync(EmailSendResult.Sent());
        _store.Setup(s => s.CompleteAsync(It.IsAny<long>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _store.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new EmailOutboxSummary(0, null, null));
    }

    public void Dispose() => _meters.Dispose();

    private static DueEmail Row(long id, EmailKind kind, Guid recipient, Guid? counterpart, Guid? request = null) =>
        new(id, Guid.Parse($"55555555-0000-0000-0000-{id:D12}"), kind, recipient, counterpart, request ?? (kind == EmailKind.ContactNotAcceptedNeutral ? null : _request), 0, _now, _now.AddMinutes(15));

    private async Task RunAsync(params DueEmail[] rows)
    {
        _store.Setup(s => s.ClaimDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(rows);
        var service = new EmailDispatchService(
            _store.Object,
            _addresses.Object,
            _contexts.Object,
            new Mock<IMatchMailContextLookup>(MockBehavior.Strict).Object,
            new EmailTemplateRenderer(Options.Create(new EmailSenderOptions { WebBaseUrl = "https://web.example" })),
            _sender.Object,
            new EmailSendThrottle(Options.Create(_budget)),
            Options.Create(_options),
            new FakeTimeProvider(_now),
            new Main.Application.Observability.MainMetrics(_meters),
            new FakeLogger<EmailDispatchService>());
        await service.RunPassAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Accepted_EachPartyGetsTheOtherPartysAddress_AndNoOneElses()
    {
        await RunAsync(
            Row(1, EmailKind.ContactAccepted, _author, _requester),
            Row(2, EmailKind.ContactAccepted, _requester, _author));

        var toAuthor = _sent.Single(message => message.To == AuthorAddress);
        var toRequester = _sent.Single(message => message.To == RequesterAddress);

        toAuthor.Text.ShouldContain(RequesterAddress);
        toAuthor.Text.ShouldNotContain("author.private");
        toAuthor.Html!.ShouldContain(RequesterAddress);
        toAuthor.ReplyTo.ShouldBe(RequesterAddress);

        toRequester.Text.ShouldContain(AuthorAddress);
        toRequester.Text.ShouldNotContain("requester.private");
        toRequester.Html!.ShouldContain(AuthorAddress);
        toRequester.ReplyTo.ShouldBe(AuthorAddress);

        _sent.ShouldAllBe(message => message.Subject == EmailTemplateRenderer.AcceptedSubject);
        _sent.ShouldAllBe(message => message.Text.Contains(Title, StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Accepted_WhenOneAccountIsGone_NeitherMailIsSent()
    {
        _addresses.Setup(a => a.FindAddressAsync(_author, It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);

        await RunAsync(
            Row(1, EmailKind.ContactAccepted, _author, _requester),
            Row(2, EmailKind.ContactAccepted, _requester, _author));

        // The author's account is gone: the author gets nothing, and the requester gets no mail that would have named a vanished address.
        _sent.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-9")]
    public async Task NotAccepted_ADeclineAnExpiryAndACancellation_AreTheSameMailToTheLetter()
    {
        // The three producers queue the very same row kind; the text depends on nothing but the listing, so nothing can tell them apart.
        await RunAsync(
            Row(1, EmailKind.ContactNotAccepted, _requester, null),
            Row(2, EmailKind.ContactNotAccepted, _requester, null),
            Row(3, EmailKind.ContactNotAccepted, _requester, null));

        _sent.Count.ShouldBe(3);
        _sent.Select(message => (message.Subject, message.Text, message.Html, message.To, message.ReplyTo)).Distinct().Count().ShouldBe(1);
        var mail = _sent[0];
        mail.Subject.ShouldBe(EmailTemplateRenderer.NotAcceptedSubject);
        mail.ReplyTo.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-9")]
    public async Task NotAccepted_NamesNoReason_NoAuthor_AndNoAddressOfAnyone()
    {
        await RunAsync(Row(1, EmailKind.ContactNotAccepted, _requester, null));

        var mail = _sent.ShouldHaveSingleItem();
        mail.Text.ShouldContain(Title);
        mail.Text.ShouldNotContain("author.private");
        mail.Text.ShouldNotContain(RequesterAddress);
        foreach (var word in new[] { "declin", "expir", "cancel", "reject", "withdr", "closed" })
        {
            mail.Text.ShouldNotContain(word, Case.Insensitive);
            mail.Html!.ShouldNotContain(word, Case.Insensitive);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Neutral_HasNoListingDataAndSharesTheNotAcceptedSubject()
    {
        await RunAsync(Row(1, EmailKind.ContactNotAcceptedNeutral, _requester, null));

        var mail = _sent.ShouldHaveSingleItem();
        mail.Subject.ShouldBe(EmailTemplateRenderer.NotAcceptedSubject);
        mail.Text.ShouldNotContain(Title);
        mail.Html!.ShouldNotContain(Title);
        mail.Text.ShouldNotContain("author.private");
        _contexts.Verify(c => c.FindAsync(It.IsAny<Guid>(), It.IsAny<EmailKind>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-7")]
    public async Task Requested_NamesTheListing_ButNothingOfTheRequester()
    {
        await RunAsync(Row(1, EmailKind.ContactRequested, _author, null));

        var mail = _sent.ShouldHaveSingleItem();
        mail.Text.ShouldContain(Title);
        mail.Text.ShouldNotContain(RequesterAddress);
        mail.Text.ShouldNotContain("requester.private");
        mail.ReplyTo.ShouldBeNull();
    }
}
