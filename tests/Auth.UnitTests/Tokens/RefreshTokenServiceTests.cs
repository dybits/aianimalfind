using System.Security.Cryptography;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Tokens;

public sealed class RefreshTokenServiceTests : IDisposable
{
    private static readonly DateTimeOffset _t0 = new(2026, 10, 4, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid _userId = TestPrincipals.AnnaId;
    private static readonly Guid _sessionId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private const string CurrentStamp = "stamp-of-anna-0001";

    private readonly Mock<IRefreshSessionRepository> _repository = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(_t0);
    private readonly AuditHarness _audit = new();
    private readonly RefreshTokenService _service;

    public RefreshTokenServiceTests()
    {
        _repository
            .Setup(r => r.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task> operation, CancellationToken token) => operation(token));

        // The user exists and has the stamp every ActiveSession was created under; the stamp tests change it.
        _repository
            .Setup(r => r.GetSecurityStampAsync(_userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CurrentStamp);

        _service = new RefreshTokenService(_repository.Object, new RandomRefreshTokenGenerator(), Options.Create(new RefreshTokenOptions()), _time, _audit.Audit);
    }

    public void Dispose() => _audit.Dispose();

    private static RefreshSession ActiveSession(DateTimeOffset createdAt, Guid? id = null, Guid? userId = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        UserId = userId ?? _userId,
        CreatedAt = createdAt,
        ExpiresAt = createdAt.AddDays(14),
        StampHash = SecurityStampHasher.Hash(CurrentStamp),
    };

    private static (string Token, RefreshToken Stored) StoredToken(RefreshSession session)
    {
        var value = new RandomRefreshTokenGenerator().Generate();
        RefreshTokenHasher.TryHash(value, out var hash);
        return (value, new RefreshToken { Id = Guid.NewGuid(), SessionId = session.Id, Session = session, TokenHash = hash });
    }

    private void SetupFind(RefreshToken? stored) =>
        _repository
            .Setup(r => r.FindTokenWithSessionAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(stored);

    private void SetupIssue(IReadOnlyList<RefreshSession> active, List<(RefreshSession Session, RefreshToken Token)>? captured = null, List<(Guid Id, RevocationReason Reason)>? revoked = null)
    {
        _repository
            .Setup(r => r.DeleteExpiredSessionsAsync(_userId, _t0.AddDays(-1), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _repository
            .Setup(r => r.GetActiveSessionsAsync(_userId, _t0, It.IsAny<CancellationToken>()))
            .ReturnsAsync(active);
        _repository
            .Setup(r => r.RevokeSessionAsync(It.IsAny<Guid>(), It.IsAny<RevocationReason>(), _t0, It.IsAny<CancellationToken>()))
            .Callback((Guid id, RevocationReason reason, DateTimeOffset _, CancellationToken _) => revoked?.Add((id, reason)))
            .Returns(Task.CompletedTask);
        _repository
            .Setup(r => r.AddSessionWithTokenAsync(It.IsAny<RefreshSession>(), It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .Callback((RefreshSession session, RefreshToken token, CancellationToken _) => captured?.Add((session, token)))
            .Returns(Task.CompletedTask);
    }

    [Fact]
    [Trait("AC", "US-8/S7")]
    public async Task IssueForNewSession_Login_StoresOnlyTheSha256HashOfTheToken()
    {
        var captured = new List<(RefreshSession Session, RefreshToken Token)>();
        SetupIssue([], captured);

        var issued = await _service.IssueForNewSessionAsync(_userId, CurrentStamp, TestContext.Current.CancellationToken);

        var (session, token) = captured.ShouldHaveSingleItem();
        var raw = Microsoft.IdentityModel.Tokens.Base64UrlEncoder.DecodeBytes(issued.Token);
        raw.Length.ShouldBe(32);
        token.TokenHash.ShouldBe(SHA256.HashData(raw));
        token.TokenHash.ShouldNotBe(raw);
        token.TokenHash.Length.ShouldBe(32);
        session.UserId.ShouldBe(_userId);
    }

    [Fact]
    [Trait("AC", "US-8/S2")]
    public async Task IssueForNewSession_Login_SessionExpiresAbsolutelyAfterFourteenDays()
    {
        var captured = new List<(RefreshSession Session, RefreshToken Token)>();
        SetupIssue([], captured);

        var issued = await _service.IssueForNewSessionAsync(_userId, CurrentStamp, TestContext.Current.CancellationToken);

        var session = captured.Single().Session;
        session.CreatedAt.ShouldBe(_t0);
        session.ExpiresAt.ShouldBe(_t0.AddDays(14));
        session.RevokedAt.ShouldBeNull();
        issued.ExpiresIn.ShouldBe(TimeSpan.FromDays(14));
    }

    [Fact]
    [Trait("AC", "US-8/S1")]
    public async Task IssueForNewSession_TwoLogins_GiveIndependentTokens()
    {
        SetupIssue([]);

        var first = await _service.IssueForNewSessionAsync(_userId, CurrentStamp, TestContext.Current.CancellationToken);
        var second = await _service.IssueForNewSessionAsync(_userId, CurrentStamp, TestContext.Current.CancellationToken);

        first.Token.ShouldNotBe(second.Token);
    }

    [Fact]
    [Trait("AC", "US-8/S1")]
    public async Task IssueForNewSession_Login_CleansUpExpiredSessionsInOneTransaction()
    {
        SetupIssue([]);

        await _service.IssueForNewSessionAsync(_userId, CurrentStamp, TestContext.Current.CancellationToken);

        _repository.Verify(r => r.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()), Times.Once);
        _repository.Verify(r => r.DeleteExpiredSessionsAsync(_userId, _t0 - TimeSpan.FromDays(1), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(9, 0)]
    [InlineData(10, 1)]
    [InlineData(12, 3)]
    [Trait("AC", "US-8/S1")]
    public async Task IssueForNewSession_ActiveSessionsAtTheCap_RevokesTheOldestOnes(int activeCount, int expectedRevoked)
    {
        var active = Enumerable.Range(0, activeCount).Select(index => ActiveSession(_t0.AddHours(-activeCount + index))).ToList();
        var revoked = new List<(Guid Id, RevocationReason Reason)>();
        SetupIssue(active, revoked: revoked);

        await _service.IssueForNewSessionAsync(_userId, CurrentStamp, TestContext.Current.CancellationToken);

        revoked.Count.ShouldBe(expectedRevoked);
        revoked.Select(item => item.Id).ShouldBe(active.Take(expectedRevoked).Select(session => session.Id));
        revoked.ShouldAllBe(item => item.Reason == RevocationReason.SessionLimit);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task IssueForNewSession_Login_StoresTheSha256OfTheSecurityStampAndNotTheStamp()
    {
        var captured = new List<(RefreshSession Session, RefreshToken Token)>();
        SetupIssue([], captured);

        await _service.IssueForNewSessionAsync(_userId, CurrentStamp, TestContext.Current.CancellationToken);

        var session = captured.ShouldHaveSingleItem().Session;
        session.StampHash.Length.ShouldBe(32);
        session.StampHash.ShouldBe(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(CurrentStamp)));
        session.StampHash.ShouldNotBe(System.Text.Encoding.UTF8.GetBytes(CurrentStamp));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task IssueForNewSession_DifferentStamps_GiveDifferentHashes()
    {
        var captured = new List<(RefreshSession Session, RefreshToken Token)>();
        SetupIssue([], captured);

        await _service.IssueForNewSessionAsync(_userId, "stamp-A", TestContext.Current.CancellationToken);
        await _service.IssueForNewSessionAsync(_userId, "stamp-B", TestContext.Current.CancellationToken);

        captured[0].Session.StampHash.ShouldNotBe(captured[1].Session.StampHash);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task IssueForNewSession_NullStamp_IsRefused()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => _service.IssueForNewSessionAsync(_userId, null!, TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Rotate_StampStillMatches_ConsumesAndRotatesAsBefore()
    {
        var session = ActiveSession(_t0.AddDays(-1), _sessionId);
        var (token, stored) = StoredToken(session);
        SetupFind(stored);
        _repository.Setup(r => r.TryConsumeAsync(stored.Id, _t0, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _repository.Setup(r => r.AddTokenAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await _service.RotateAsync(token, TestContext.Current.CancellationToken);

        result.Succeeded.ShouldBeTrue();
        _repository.Verify(r => r.GetSecurityStampAsync(_userId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Rotate_StampChanged_IsRejectedRevokesTheSessionWithReasonSixAndNeverConsumes()
    {
        var session = ActiveSession(_t0.AddDays(-1), _sessionId);
        var (token, stored) = StoredToken(session);
        SetupFind(stored);
        _repository.Setup(r => r.GetSecurityStampAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync("the-stamp-after-the-google-link");
        _repository
            .Setup(r => r.RevokeSessionAsync(_sessionId, RevocationReason.SecurityStampChanged, _t0, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var result = await _service.RotateAsync(token, TestContext.Current.CancellationToken);

        result.Succeeded.ShouldBeFalse();
        result.Reason.ShouldBe(RefreshRejectionReason.SecurityStampChanged);
        result.Token.ShouldBeNull();
        ((byte)RevocationReason.SecurityStampChanged).ShouldBe((byte)6);
        _repository.Verify(r => r.RevokeSessionAsync(_sessionId, RevocationReason.SecurityStampChanged, _t0, It.IsAny<CancellationToken>()), Times.Once);
        _repository.Verify(r => r.TryConsumeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _repository.Verify(r => r.AddTokenAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
        _audit.AuditRecords.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Rotate_RacingLogin_SessionCreatedWithTheStampBeforeTheLinkIsRejectedAtItsFirstRotation()
    {
        // The login read the account (stamp "old"), the link then changed the stamp and revoked the sessions that existed, and
        // only afterwards the login created its session: it is bound to "old", so it dies at the first rotation.
        var captured = new List<(RefreshSession Session, RefreshToken Token)>();
        SetupIssue([], captured);
        var issued = await _service.IssueForNewSessionAsync(_userId, "old-stamp", TestContext.Current.CancellationToken);
        var (session, storedToken) = captured.Single();
        session.Id = _sessionId;
        storedToken.Id = Guid.NewGuid();
        storedToken.SessionId = _sessionId;
        storedToken.Session = session;
        SetupFind(storedToken);
        _repository.Setup(r => r.GetSecurityStampAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync("new-stamp-after-the-link");
        _repository
            .Setup(r => r.RevokeSessionAsync(_sessionId, RevocationReason.SecurityStampChanged, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var result = await _service.RotateAsync(issued.Token, TestContext.Current.CancellationToken);

        result.Reason.ShouldBe(RefreshRejectionReason.SecurityStampChanged);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Rotate_UserNoLongerExists_IsRejectedWithoutRevokingOrConsuming()
    {
        var session = ActiveSession(_t0.AddDays(-1), _sessionId);
        var (token, stored) = StoredToken(session);
        SetupFind(stored);
        _repository.Setup(r => r.GetSecurityStampAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);

        var result = await _service.RotateAsync(token, TestContext.Current.CancellationToken);

        result.Reason.ShouldBe(RefreshRejectionReason.UserNotFound);
        _repository.Verify(r => r.TryConsumeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _repository.Verify(r => r.RevokeSessionAsync(It.IsAny<Guid>(), It.IsAny<RevocationReason>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Rotate_SessionWithoutAUsableStampHash_FailsClosed(int length)
    {
        var session = ActiveSession(_t0.AddDays(-1), _sessionId);
        session.StampHash = new byte[length];
        var (token, stored) = StoredToken(session);
        SetupFind(stored);
        _repository
            .Setup(r => r.RevokeSessionAsync(_sessionId, RevocationReason.SecurityStampChanged, _t0, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var result = await _service.RotateAsync(token, TestContext.Current.CancellationToken);

        result.Reason.ShouldBe(RefreshRejectionReason.SecurityStampChanged);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Rotate_SessionOfAMigratedRowWithThirtyTwoZeroBytes_NeverMatchesARealStamp()
    {
        var session = ActiveSession(_t0.AddDays(-1), _sessionId);
        session.StampHash = new byte[32];
        var (token, stored) = StoredToken(session);
        SetupFind(stored);
        _repository
            .Setup(r => r.RevokeSessionAsync(_sessionId, RevocationReason.SecurityStampChanged, _t0, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var result = await _service.RotateAsync(token, TestContext.Current.CancellationToken);

        result.Reason.ShouldBe(RefreshRejectionReason.SecurityStampChanged);
        SecurityStampHasher.Matches(new byte[32], CurrentStamp).ShouldBeFalse();
        SecurityStampHasher.Matches(new byte[32], string.Empty).ShouldBeFalse();
        SecurityStampHasher.Matches(null, CurrentStamp).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public void SecurityStampHasher_MatchesOnlyTheExactStamp()
    {
        var hash = SecurityStampHasher.Hash("stamp-1");

        SecurityStampHasher.Matches(hash, "stamp-1").ShouldBeTrue();
        SecurityStampHasher.Matches(hash, "stamp-2").ShouldBeFalse();
        SecurityStampHasher.Matches(hash, "STAMP-1").ShouldBeFalse();
        SecurityStampHasher.Matches(hash, null).ShouldBeFalse();
        SecurityStampHasher.Hash(null).ShouldBe(SecurityStampHasher.Hash(string.Empty));
    }

    [Fact]
    [Trait("AC", "US-8/S1")]
    public async Task Rotate_ValidToken_ConsumesItAndStoresASuccessorInTheSameSession()
    {
        var session = ActiveSession(_t0.AddDays(-1), _sessionId);
        var (token, stored) = StoredToken(session);
        SetupFind(stored);
        RefreshToken? successor = null;
        _repository.Setup(r => r.TryConsumeAsync(stored.Id, _t0, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _repository
            .Setup(r => r.AddTokenAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .Callback((RefreshToken added, CancellationToken _) => successor = added)
            .Returns(Task.CompletedTask);

        var result = await _service.RotateAsync(token, TestContext.Current.CancellationToken);

        result.Succeeded.ShouldBeTrue();
        result.UserId.ShouldBe(_userId);
        var issued = result.Token.ShouldNotBeNull();
        issued.Token.ShouldNotBe(token);
        issued.SessionId.ShouldBe(_sessionId);
        successor.ShouldNotBeNull().SessionId.ShouldBe(_sessionId);
        RefreshTokenHasher.TryHash(issued.Token, out var expectedHash).ShouldBeTrue();
        successor.TokenHash.ShouldBe(expectedHash);
        successor.TokenHash.ShouldNotBe(stored.TokenHash);
        _repository.Verify(r => r.RevokeSessionAsync(It.IsAny<Guid>(), It.IsAny<RevocationReason>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "US-8/S2")]
    public async Task Rotate_Twice_DoesNotExtendTheSessionLifetime()
    {
        var session = ActiveSession(_t0, _sessionId);
        var (first, storedFirst) = StoredToken(session);
        SetupFind(storedFirst);
        _repository.Setup(r => r.TryConsumeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _repository.Setup(r => r.AddTokenAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        _time.Advance(TimeSpan.FromDays(3));
        var afterThreeDays = await _service.RotateAsync(first, TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromDays(4));
        var afterSevenDays = await _service.RotateAsync(first, TestContext.Current.CancellationToken);

        afterThreeDays.Token.ShouldNotBeNull().ExpiresIn.ShouldBe(TimeSpan.FromDays(11));
        afterSevenDays.Token.ShouldNotBeNull().ExpiresIn.ShouldBe(TimeSpan.FromDays(7));
        session.ExpiresAt.ShouldBe(_t0.AddDays(14));
    }

    [Fact]
    [Trait("AC", "US-8/S2")]
    public async Task Rotate_SessionExpiresExactlyNow_IsRejected()
    {
        var session = ActiveSession(_t0.AddDays(-14), _sessionId);
        var (token, stored) = StoredToken(session);
        SetupFind(stored);

        var result = await _service.RotateAsync(token, TestContext.Current.CancellationToken);

        result.Succeeded.ShouldBeFalse();
        result.Reason.ShouldBe(RefreshRejectionReason.RevokedOrExpired);
        _repository.Verify(r => r.TryConsumeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "US-8/S2")]
    public async Task Rotate_FourteenDaysOldSession_IsRejectedAndOneSecondEarlierIsAccepted()
    {
        var session = ActiveSession(_t0, _sessionId);
        var (token, stored) = StoredToken(session);
        SetupFind(stored);
        _repository.Setup(r => r.TryConsumeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _repository.Setup(r => r.AddTokenAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        _time.Advance(TimeSpan.FromDays(14) - TimeSpan.FromSeconds(1));
        var justInTime = await _service.RotateAsync(token, TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromSeconds(1));
        var tooLate = await _service.RotateAsync(token, TestContext.Current.CancellationToken);

        justInTime.Succeeded.ShouldBeTrue();
        tooLate.Succeeded.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-8/S3")]
    public async Task Rotate_RevokedSession_IsRejectedWithoutConsuming()
    {
        var session = ActiveSession(_t0.AddDays(-1), _sessionId);
        session.RevokedAt = _t0.AddHours(-1);
        var (token, stored) = StoredToken(session);
        SetupFind(stored);

        var result = await _service.RotateAsync(token, TestContext.Current.CancellationToken);

        result.Reason.ShouldBe(RefreshRejectionReason.RevokedOrExpired);
        _repository.Verify(r => r.TryConsumeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "US-8/S3")]
    public async Task Rotate_ConsumedToken_RevokesTheWholeSessionOnceAndAuditsTheReuse()
    {
        var session = ActiveSession(_t0.AddDays(-1), _sessionId);
        var (token, stored) = StoredToken(session);
        stored.ConsumedAt = _t0.AddHours(-1);
        SetupFind(stored);
        _repository.Setup(r => r.TryConsumeAsync(stored.Id, _t0, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _repository
            .Setup(r => r.RevokeSessionAsync(_sessionId, RevocationReason.ReuseDetected, _t0, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var result = await _service.RotateAsync(token, TestContext.Current.CancellationToken);

        result.Succeeded.ShouldBeFalse();
        result.Reason.ShouldBe(RefreshRejectionReason.ReuseDetected);
        result.Token.ShouldBeNull();
        _repository.Verify(r => r.RevokeSessionAsync(_sessionId, RevocationReason.ReuseDetected, _t0, It.IsAny<CancellationToken>()), Times.Once);
        _repository.Verify(r => r.AddTokenAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);

        var record = _audit.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1203);
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldContain(_sessionId.ToString());
        record.Message.ShouldNotContain(token);
    }

    [Fact]
    [Trait("AC", "US-8/S4")]
    public async Task Rotate_SessionRevokedBetweenReadAndConsume_IsRejectedWithoutRevokingOrAnAlarm()
    {
        var session = ActiveSession(_t0.AddDays(-1), _sessionId);
        var (token, stored) = StoredToken(session);
        var revokedByLogout = new RefreshToken { Id = stored.Id, SessionId = _sessionId, TokenHash = stored.TokenHash, Session = new RefreshSession { Id = _sessionId, UserId = _userId, CreatedAt = session.CreatedAt, ExpiresAt = session.ExpiresAt, RevokedAt = _t0 } };
        _repository
            .SetupSequence(r => r.FindTokenWithSessionAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(stored)
            .ReturnsAsync(revokedByLogout);
        _repository.Setup(r => r.TryConsumeAsync(stored.Id, _t0, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var result = await _service.RotateAsync(token, TestContext.Current.CancellationToken);

        result.Reason.ShouldBe(RefreshRejectionReason.RevokedOrExpired);
        _repository.Verify(r => r.RevokeSessionAsync(It.IsAny<Guid>(), It.IsAny<RevocationReason>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _repository.Verify(r => r.AddTokenAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
        _audit.AuditRecords.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "US-8/S3")]
    public async Task Rotate_TokenDeletedBetweenReadAndConsume_IsRejectedAsNotFound()
    {
        var (token, stored) = StoredToken(ActiveSession(_t0.AddDays(-1), _sessionId));
        _repository
            .SetupSequence(r => r.FindTokenWithSessionAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(stored)
            .ReturnsAsync((RefreshToken?)null);
        _repository.Setup(r => r.TryConsumeAsync(stored.Id, _t0, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        (await _service.RotateAsync(token, TestContext.Current.CancellationToken)).Reason.ShouldBe(RefreshRejectionReason.NotFound);
    }

    [Fact]
    [Trait("AC", "US-8/S3")]
    public async Task Rotate_ConsumeFailsButTokenIsNotMarkedConsumed_IsIndeterminateAndKeepsTheSession()
    {
        var session = ActiveSession(_t0.AddDays(-1), _sessionId);
        var (token, stored) = StoredToken(session);
        SetupFind(stored);
        _repository.Setup(r => r.TryConsumeAsync(stored.Id, _t0, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var result = await _service.RotateAsync(token, TestContext.Current.CancellationToken);

        result.Reason.ShouldBe(RefreshRejectionReason.Indeterminate);
        _repository.Verify(r => r.RevokeSessionAsync(It.IsAny<Guid>(), It.IsAny<RevocationReason>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _audit.AuditRecords.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "US-8/S3")]
    public async Task Rotate_RetriedTransactionSeesItsOwnCommittedConsume_DoesNotRevokeTheSessionOrRaiseAnAlarm()
    {
        var session = ActiveSession(_t0.AddDays(-1), _sessionId);
        var (token, stored) = StoredToken(session);

        // The first attempt commits on the server but the connection drops; the execution strategy runs the operation again.
        SetupFind(stored);
        _repository.SetupSequence(r => r.TryConsumeAsync(stored.Id, _t0, It.IsAny<CancellationToken>())).ReturnsAsync(true).ReturnsAsync(false);
        _repository.Setup(r => r.AddTokenAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _repository
            .Setup(r => r.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task> operation, CancellationToken cancellation) =>
            {
                await operation(cancellation);
                stored.ConsumedAt = _t0;
                await operation(cancellation);
            });

        var result = await _service.RotateAsync(token, TestContext.Current.CancellationToken);

        result.Succeeded.ShouldBeFalse();
        result.Reason.ShouldBe(RefreshRejectionReason.Indeterminate);
        _repository.Verify(r => r.RevokeSessionAsync(It.IsAny<Guid>(), It.IsAny<RevocationReason>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _audit.AuditRecords.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "US-8/S3")]
    public async Task Rotate_Reuse_IsAuditedOnceAfterTheTransaction()
    {
        var session = ActiveSession(_t0.AddDays(-1), _sessionId);
        var (token, stored) = StoredToken(session);
        stored.ConsumedAt = _t0.AddHours(-1);
        SetupFind(stored);
        _repository.Setup(r => r.TryConsumeAsync(stored.Id, _t0, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var auditedInsideTransaction = -1;
        _repository
            .Setup(r => r.RevokeSessionAsync(_sessionId, RevocationReason.ReuseDetected, _t0, It.IsAny<CancellationToken>()))
            .Callback(() => auditedInsideTransaction = _audit.AuditRecords.Count)
            .Returns(Task.CompletedTask);

        await _service.RotateAsync(token, TestContext.Current.CancellationToken);

        auditedInsideTransaction.ShouldBe(0);
        _audit.AuditRecords.ShouldHaveSingleItem().Id.Id.ShouldBe(1203);
    }

    [Fact]
    [Trait("AC", "US-8/S3")]
    public async Task Rotate_UnknownToken_IsRejectedAsNotFound()
    {
        SetupFind(null);

        var result = await _service.RotateAsync(new RandomRefreshTokenGenerator().Generate(), TestContext.Current.CancellationToken);

        result.Reason.ShouldBe(RefreshRejectionReason.NotFound);
        _repository.Verify(r => r.TryConsumeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-token")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [Trait("AC", "US-8/S7")]
    public async Task Rotate_MalformedToken_IsRejectedWithoutAnyRepositoryCall(string? token)
    {
        var result = await _service.RotateAsync(token, TestContext.Current.CancellationToken);

        result.Succeeded.ShouldBeFalse();
        result.Reason.ShouldBe(RefreshRejectionReason.Malformed);
        _repository.Verify(r => r.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()), Times.Never);
        _repository.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "US-8/S5")]
    public async Task Revoke_OwnActiveSession_RevokesItWithReasonLogoutAndAudits()
    {
        var session = ActiveSession(_t0.AddDays(-1), _sessionId);
        var (token, stored) = StoredToken(session);
        SetupFind(stored);
        _repository
            .Setup(r => r.RevokeSessionAsync(_sessionId, RevocationReason.Logout, _t0, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var revoked = await _service.RevokeAsync(token, _userId, TestContext.Current.CancellationToken);

        revoked.ShouldBeTrue();
        _repository.Verify(r => r.RevokeSessionAsync(_sessionId, RevocationReason.Logout, _t0, It.IsAny<CancellationToken>()), Times.Once);
        _audit.AuditRecords.ShouldHaveSingleItem().Id.Id.ShouldBe(1301);
    }

    [Fact]
    [Trait("AC", "US-8/S5")]
    public async Task Revoke_AnotherUsersSession_RevokesNothing()
    {
        var session = ActiveSession(_t0.AddDays(-1), _sessionId, userId: TestPrincipals.BenId);
        var (token, stored) = StoredToken(session);
        SetupFind(stored);

        var revoked = await _service.RevokeAsync(token, _userId, TestContext.Current.CancellationToken);

        revoked.ShouldBeFalse();
        _repository.Verify(r => r.RevokeSessionAsync(It.IsAny<Guid>(), It.IsAny<RevocationReason>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _audit.AuditRecords.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "US-8/S5")]
    public async Task Revoke_AlreadyRevokedSession_IsANoOp()
    {
        var session = ActiveSession(_t0.AddDays(-1), _sessionId);
        session.RevokedAt = _t0.AddHours(-2);
        var (token, stored) = StoredToken(session);
        SetupFind(stored);

        (await _service.RevokeAsync(token, _userId, TestContext.Current.CancellationToken)).ShouldBeFalse();

        _repository.Verify(r => r.RevokeSessionAsync(It.IsAny<Guid>(), It.IsAny<RevocationReason>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "US-8/S5")]
    public async Task Revoke_UnknownToken_IsANoOp()
    {
        SetupFind(null);

        (await _service.RevokeAsync(new RandomRefreshTokenGenerator().Generate(), _userId, TestContext.Current.CancellationToken)).ShouldBeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    [Trait("AC", "US-8/S5")]
    public async Task Revoke_MalformedToken_IsANoOpWithoutAnyRepositoryCall(string? token)
    {
        (await _service.RevokeAsync(token, _userId, TestContext.Current.CancellationToken)).ShouldBeFalse();

        _repository.Verify(r => r.FindTokenWithSessionAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
