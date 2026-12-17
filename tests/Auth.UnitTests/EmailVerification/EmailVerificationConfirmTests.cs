using AIAnimalFind.Email;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.EmailVerification;

/// <summary>The decision table of opening a verification link (FEAT-013 T6, ADR-0025), one test per branch, over a real UserManager with an in-memory store.</summary>
public sealed class EmailVerificationConfirmTests : IDisposable
{
    private const string Token = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IEmailVerificationStore> _store = new(MockBehavior.Strict);
    private readonly Mock<ITransactionRunner> _transactions = new(MockBehavior.Strict);
    private readonly AuditHarness _audit = new();
    private readonly TestIdentity _identity = TestIdentity.Create();
    private readonly AppUser _user;
    private readonly string _stampBefore;
    private int _committed;
    private int _rolledBack;

    public EmailVerificationConfirmTests()
    {
        _user = new AppUser { Id = Guid.NewGuid(), UserName = "someone@example.test", Email = "someone@example.test", EmailConfirmed = false, SecurityStamp = "stamp-before", CreatedAt = _time.GetUtcNow() };
        _identity.Store.Seed(_user);
        _stampBefore = _user.SecurityStamp!;

        _transactions.Setup(t => t.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> operation, CancellationToken ct) =>
            {
                if (await operation(ct))
                {
                    _committed++;
                }
                else
                {
                    _rolledBack++;
                }
            });
    }

    public void Dispose()
    {
        _audit.Dispose();
        _identity.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateTimeOffset Now => _time.GetUtcNow();

    private EmailVerificationService Service() => new(
        _store.Object,
        _transactions.Object,
        Mock.Of<IEmailVerificationTokenGenerator>(MockBehavior.Strict),
        Mock.Of<IEmailSender>(MockBehavior.Strict),
        new EmailSendThrottle(Options.Create(new EmailSendBudgetOptions())),
        new FakeSendBudget(),
        new FakeEmailSendLog(),
        new DeletionConfirmationBacklog(),
        Options.Create(new EmailVerificationOptions()),
        Options.Create(new EmailSenderOptions()),
        _identity.UserManager,
        TestRemoval.Off(),
        _time,
        _audit.Audit,
        _audit.LoggerFactory.CreateLogger<EmailVerificationService>());

    private VerificationLink Link(TimeSpan? expiresIn = null, bool consumed = false, bool superseded = false) => new(
        Guid.NewGuid(),
        _user.Id,
        Now + (expiresIn ?? TimeSpan.FromHours(22)),
        consumed ? Now - TimeSpan.FromMinutes(5) : null,
        superseded ? Now - TimeSpan.FromMinutes(5) : null);

    private void Finds(VerificationLink? link) =>
        _store.Setup(s => s.FindLinkAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>())).ReturnsAsync(link);

    private void NothingChanged()
    {
        _store.Verify(s => s.ConsumeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _user.EmailConfirmed.ShouldBeFalse();
        _committed.ShouldBe(0);
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S4")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("tooshort")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAB")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA+")]
    public async Task MalformedToken_IsInvalid_WithoutAStoreCall(string? token)
    {
        var result = await Service().ConfirmAsync(token, Ct);

        result.ShouldBe(EmailVerificationConfirmResult.Invalid);
        _store.VerifyNoOtherCalls();
        _transactions.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S4")]
    public async Task UnknownHash_IsInvalid_AndChangesNothing()
    {
        Finds(null);

        (await Service().ConfirmAsync(Token, Ct)).ShouldBe(EmailVerificationConfirmResult.Invalid);

        NothingChanged();
        _rolledBack.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S4")]
    public async Task LinkOfADeletedUser_IsInvalid()
    {
        Finds(new VerificationLink(Guid.NewGuid(), Guid.NewGuid(), Now.AddHours(1), null, null));

        (await Service().ConfirmAsync(Token, Ct)).ShouldBe(EmailVerificationConfirmResult.Invalid);

        NothingChanged();
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S5")]
    [InlineData(false, false, 22)]
    [InlineData(true, false, 22)]
    [InlineData(false, true, 22)]
    [InlineData(false, false, -1)]
    public async Task AlreadyVerifiedUser_WithAnyOldLink_GetsAlreadyVerified(bool consumed, bool superseded, int expiresInHours)
    {
        _user.EmailConfirmed = true;
        Finds(Link(TimeSpan.FromHours(expiresInHours), consumed, superseded));

        (await Service().ConfirmAsync(Token, Ct)).ShouldBe(EmailVerificationConfirmResult.AlreadyVerified);

        _store.Verify(s => s.ConsumeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _committed.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S3")]
    public async Task ConsumedLink_IsNoLongerValid_AndChangesNothing()
    {
        Finds(Link(consumed: true));

        (await Service().ConfirmAsync(Token, Ct)).ShouldBe(EmailVerificationConfirmResult.NoLongerValid);

        NothingChanged();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S3")]
    public async Task SupersededLink_IsNoLongerValid_AndChangesNothing()
    {
        Finds(Link(superseded: true));

        (await Service().ConfirmAsync(Token, Ct)).ShouldBe(EmailVerificationConfirmResult.NoLongerValid);

        NothingChanged();
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S2")]
    [InlineData(0)]
    [InlineData(-3600)]
    public async Task ExpiredLink_IsExpired_AndChangesNothing(int expiresInSeconds)
    {
        Finds(Link(TimeSpan.FromSeconds(expiresInSeconds)));

        (await Service().ConfirmAsync(Token, Ct)).ShouldBe(EmailVerificationConfirmResult.Expired);

        NothingChanged();
        _rolledBack.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public async Task ValidLink_ConsumesTheLink_ConfirmsTheAddress_AndKeepsTheSecurityStamp()
    {
        var link = Link();
        Finds(link);
        _store.Setup(s => s.ConsumeAsync(link.Id, Now, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        using var confirmed = _audit.Collect("auth.email_verification.confirmed");

        var result = await Service().ConfirmAsync(Token, Ct);

        result.ShouldBe(EmailVerificationConfirmResult.Verified);
        _user.EmailConfirmed.ShouldBeTrue();
        _user.SecurityStamp.ShouldBe(_stampBefore, "no session may be revoked (ADR-0025)");
        _committed.ShouldBe(1);
        _store.Verify(s => s.ConsumeAsync(link.Id, Now, It.IsAny<CancellationToken>()), Times.Once);
        confirmed.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["result"].ShouldBe("verified");
        _audit.Logs.GetSnapshot().ShouldContain(record => record.Id.Id == 1802 && record.Message.Contains(_user.Id.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S5")]
    public async Task SecondUseOfTheSameLink_AfterSuccess_IsAlreadyVerified()
    {
        var link = Link();
        Finds(link);
        _store.Setup(s => s.ConsumeAsync(link.Id, Now, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var service = Service();
        (await service.ConfirmAsync(Token, Ct)).ShouldBe(EmailVerificationConfirmResult.Verified);

        (await service.ConfirmAsync(Token, Ct)).ShouldBe(EmailVerificationConfirmResult.AlreadyVerified);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S3")]
    public async Task LostRaceOnTheLink_IsNoLongerValid()
    {
        var link = Link();
        Finds(link);
        _store.Setup(s => s.ConsumeAsync(link.Id, Now, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        (await Service().ConfirmAsync(Token, Ct)).ShouldBe(EmailVerificationConfirmResult.NoLongerValid);

        _user.EmailConfirmed.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public async Task ConcurrencyFailure_IsRetriedOnce_ThenSucceeds()
    {
        var link = Link();
        Finds(link);
        _store.Setup(s => s.ConsumeAsync(link.Id, Now, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _identity.Store.SnapshotPerLookup = true; // like a fresh DbContext per attempt: the failed attempt leaves no change behind
        _identity.Store.FailNextUpdateWithConcurrency = true;

        (await Service().ConfirmAsync(Token, Ct)).ShouldBe(EmailVerificationConfirmResult.Verified);

        _identity.Store.Users.Single(user => user.Id == _user.Id).EmailConfirmed.ShouldBeTrue();
        _audit.Logs.GetSnapshot().ShouldContain(record => record.Id.Id == 3811);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public async Task ConcurrencyFailureTwice_Propagates()
    {
        var link = Link();
        Finds(link);
        _store.Setup(s => s.ConsumeAsync(link.Id, Now, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var failures = 0;
        _transactions.Setup(t => t.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                failures++;
                throw new DbUpdateConcurrencyException();
            });

        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => Service().ConfirmAsync(Token, Ct));

        failures.ShouldBe(2);
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-5/S1")]
    [InlineData("expired")]
    [InlineData("no_longer_valid")]
    [InlineData("invalid")]
    [InlineData("already_verified")]
    public async Task EveryResult_IsCountedOnceWithItsTag(string expected)
    {
        switch (expected)
        {
            case "expired":
                Finds(Link(TimeSpan.FromSeconds(-1)));
                break;
            case "no_longer_valid":
                Finds(Link(consumed: true));
                break;
            case "already_verified":
                _user.EmailConfirmed = true;
                Finds(Link());
                break;
            default:
                Finds(null);
                break;
        }

        using var confirmed = _audit.Collect("auth.email_verification.confirmed");

        await Service().ConfirmAsync(Token, Ct);

        confirmed.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["result"].ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-Privacy")]
    public async Task NothingSensitive_IsLogged()
    {
        Finds(Link(consumed: true));

        await Service().ConfirmAsync(Token, Ct);

        foreach (var record in _audit.Logs.GetSnapshot())
        {
            record.Message.ShouldNotContain(Token);
            record.Message.ShouldNotContain("example.test");
            record.Message.ShouldNotContain(Convert.ToHexString(EmailVerificationTokenHasher.HashToken(Token)), Case.Insensitive);
        }
    }
}
