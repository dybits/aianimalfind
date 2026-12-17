using AIAnimalFind.Email;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.UnverifiedRemoval;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.EmailVerification;

/// <summary>The removal rule in the verification mail (FEAT-040, ADR-0043): the line in text and HTML, no line without a moment, a resend never changes the moment.</summary>
public sealed class EmailVerificationRemovalLineTests : IDisposable
{
    private const string Address = "secret.person@example.test";
    private const string Token = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private static readonly Guid _user = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly DateTimeOffset _start = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _due = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(_start);
    private readonly Mock<IEmailVerificationStore> _store = new(MockBehavior.Strict);
    private readonly Mock<ITransactionRunner> _transactions = new(MockBehavior.Strict);
    private readonly Mock<IEmailVerificationTokenGenerator> _tokens = new(MockBehavior.Strict);
    private readonly Mock<IEmailSender> _sender = new(MockBehavior.Strict);
    private readonly AuditHarness _audit = new();
    private readonly TestIdentity _identity = TestIdentity.Create();
    private readonly List<EmailMessage> _sent = [];

    public EmailVerificationRemovalLineTests()
    {
        _transactions.Setup(t => t.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> operation, CancellationToken ct) => await operation(ct));
        _tokens.Setup(t => t.Generate()).Returns(Token);
        _store.Setup(s => s.IssueAsync(_user, It.IsAny<byte[]>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback((EmailMessage message, CancellationToken _) => _sent.Add(message))
            .ReturnsAsync(EmailSendResult.Sent());
    }

    public void Dispose()
    {
        _audit.Dispose();
        _identity.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private EmailVerificationService Service(UnverifiedRemovalMode mode) => new(
        _store.Object,
        _transactions.Object,
        _tokens.Object,
        _sender.Object,
        new EmailSendThrottle(Options.Create(new EmailSendBudgetOptions { MaxPerMinute = 5, MaxPerHour = 5 })),
        new FakeSendBudget(),
        new FakeEmailSendLog(),
        new DeletionConfirmationBacklog(),
        Options.Create(new EmailVerificationOptions()),
        Options.Create(new EmailSenderOptions { WebBaseUrl = "https://app.example.test" }),
        _identity.UserManager,
        TestRemoval.With(mode),
        _time,
        _audit.Audit,
        _audit.LoggerFactory.CreateLogger<EmailVerificationService>());

    private async Task Account(DateTimeOffset? moment, string role = "User", bool google = false, bool kept = false)
    {
        var user = new Auth.Infrastructure.Identity.AppUser { Id = _user, UserName = "a@example.test", Email = "a@example.test", RemovalKept = kept };
        (await _identity.UserManager.CreateAsync(user, "Sunny-Meadow-42")).Succeeded.ShouldBeTrue();
        (await _identity.UserManager.AddToRoleAsync(user, role)).Succeeded.ShouldBeTrue();
        if (google)
        {
            _identity.Store.SeedLogin(user, "Google", "g-1");
        }

        AccountRow(moment);
    }

    private void AccountRow(DateTimeOffset? moment) =>
        _store.Setup(s => s.LockAccountAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(new VerificationAccount(Address, false, moment));

    [Theory]
    [Trait("AC", "FEAT-040/US-4/S2")]
    [InlineData(UnverifiedRemovalMode.Announce)]
    [InlineData(UnverifiedRemovalMode.Remove)]
    public async Task TheMail_TellsTheStoredMoment_InTextAndHtml(UnverifiedRemovalMode mode)
    {
        await Account(_due);

        await Service(mode).IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        var message = _sent.ShouldHaveSingleItem();
        const string Line = "If this address is not verified by 24 December 2026, 12:00 UTC, the account is deleted. A new link does not extend this time.";
        message.Text.ShouldContain(Line);
        message.Html!.ShouldContain("<p>" + Line + "</p>");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S2")]
    public async Task APastMoment_SaysTheAccountIsDue()
    {
        await Account(_start - TimeSpan.FromHours(2));

        await Service(UnverifiedRemovalMode.Remove).IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        var message = _sent.ShouldHaveSingleItem();
        message.Text.ShouldContain("This account is due for removal. Confirm now to keep it.");
        message.Html!.ShouldContain("<p>This account is due for removal. Confirm now to keep it.</p>");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S2")]
    public async Task NoMoment_GivesNoLine()
    {
        await Account(null);

        await Service(UnverifiedRemovalMode.Remove).IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        var message = _sent.ShouldHaveSingleItem();
        message.Text.ShouldNotContain("deleted");
        message.Text.ShouldNotContain("removal");
        message.Html!.ShouldNotContain("deleted");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S2")]
    public async Task WhenTheRemovalIsOff_TheMailHasNoLine_EvenWithAMoment()
    {
        await Account(_due);

        await Service(UnverifiedRemovalMode.Off).IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        var message = _sent.ShouldHaveSingleItem();
        message.Text.ShouldNotContain("deleted");
        message.Html!.ShouldNotContain("deleted");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S4")]
    public async Task AResend_ChangesNoMoment_TheStoreHasNoWayToAndTheStrictMockSawNothingElse()
    {
        await Account(_due);
        _store.Setup(s => s.GetHistoryAsync(_user, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VerificationHistory(null, 0, null));

        await Service(UnverifiedRemovalMode.Remove).IssueAsync(_user, EmailVerificationOrigin.Resend, Ct);

        // The Strict store would have thrown on any call that is not set up; none of its methods can write a removal moment.
        typeof(IEmailVerificationStore).GetMethods()
            .SelectMany(method => method.GetParameters())
            .ShouldNotContain(parameter => parameter.Name!.Contains("removal", StringComparison.OrdinalIgnoreCase));
        _store.Verify(s => s.LockAccountAsync(_user, It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.IssueAsync(_user, It.IsAny<byte[]>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-4/S2")]
    [InlineData("Moderator", false, false)]
    [InlineData("Admin", false, false)]
    [InlineData("User", true, false)]
    [InlineData("User", false, true)]
    public async Task ANonCandidate_GetsNoLine_SameRuleAsMe(string role, bool google, bool kept)
    {
        await Account(_due, role, google, kept);

        await Service(UnverifiedRemovalMode.Remove).IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        var message = _sent.ShouldHaveSingleItem();
        message.Text.ShouldNotContain("deleted");
        message.Html!.ShouldNotContain("deleted");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S2")]
    public void TheTemplate_WithoutAMoment_IsTheOldTextByteForByte()
    {
        var old = EmailVerificationTemplate.Render(Guid.NewGuid(), Address, "https://app.example.test", Token, TimeSpan.FromHours(24));

        old.Text.ShouldBe(
            "Please verify your e-mail address by opening this link and pressing the confirm button:\n" +
            "https://app.example.test/verify-email?token=" + Token + "\n\n" +
            "The link works for 24 hours and only once.\n" +
            "If you did not register, ignore this e-mail.\n");
        old.Html!.ShouldEndWith("<p>If you did not register, ignore this e-mail.</p>");
        EmailVerificationTemplate.Render(Guid.NewGuid(), Address, "https://app.example.test", Token, TimeSpan.FromHours(24), _due, null).Text.ShouldBe(old.Text);
        EmailVerificationTemplate.Render(Guid.NewGuid(), Address, "https://app.example.test", Token, TimeSpan.FromHours(24), null, _start).Text.ShouldBe(old.Text);
    }
}
