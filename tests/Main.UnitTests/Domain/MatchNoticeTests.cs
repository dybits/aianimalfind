using Main.Domain.Authors;
using Main.Domain.Email;
using Main.Domain.MatchNotices;

namespace Main.UnitTests.Domain;

/// <summary>The match-mail ledger row, the pure rules and the author/outbox additions (FEAT-025 T1).</summary>
public sealed class MatchNoticeTests
{
    private static readonly Guid _id = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid _own = Guid.Parse("22222222-0000-0000-0000-000000000001");
    private static readonly Guid _other = Guid.Parse("22222222-0000-0000-0000-000000000002");
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset _now = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    private static MatchNotice Pending(MatchNoticeSource source = MatchNoticeSource.Ai, int? score = 83) =>
        MatchNotice.DetectedPending(_id, _own, _other, _user, source, score, _now);

    [Theory]
    [Trait("AC", "FEAT-025/US-2")]
    [InlineData(79, false)]
    [InlineData(80, true)]
    [InlineData(100, true)]
    [InlineData(0, false)]
    public void IsStrong_UsesTheShownWholePercentage(int shown, bool expected) =>
        MatchNoticeRules.IsStrong(shown, 80).ShouldBe(expected);

    [Fact]
    public void UtcDayStart_AndNext_AreMidnightUtc()
    {
        var late = new DateTimeOffset(2026, 11, 30, 23, 59, 59, TimeSpan.Zero);
        var midnight = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        MatchNoticeRules.UtcDayStart(late).ShouldBe(new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero));
        MatchNoticeRules.UtcDayStart(midnight).ShouldBe(midnight);
        MatchNoticeRules.NextUtcDayStart(late).ShouldBe(midnight);
    }

    [Fact]
    public void UtcDayStart_ForANonUtcOffset_UsesTheUtcDay()
    {
        var local = new DateTimeOffset(2026, 12, 1, 1, 30, 0, TimeSpan.FromHours(2));

        MatchNoticeRules.UtcDayStart(local).ShouldBe(new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(13, false)]
    [InlineData(14, false)]
    [InlineData(15, true)]
    public void IsExpired_IsOlderThanTheCarryAge(int days, bool expected) =>
        MatchNoticeRules.IsExpired(_now, _now.AddDays(days), 14).ShouldBe(expected);

    [Fact]
    public void DetectedPending_StartsPendingWithoutDecision()
    {
        var notice = Pending();

        notice.State.ShouldBe(MatchNoticeState.Pending);
        notice.SkipReason.ShouldBeNull();
        notice.QueuedAt.ShouldBeNull();
        notice.DecidedAt.ShouldBeNull();
        notice.ScorePercent.ShouldBe(83);
        notice.RecipientUserId.ShouldBe(_user);
    }

    [Fact]
    public void DetectedPending_ChipSource_HasNoScore() =>
        Pending(MatchNoticeSource.Chip, 100).ScorePercent.ShouldBeNull();

    [Fact]
    public void DetectedSkipped_IsDecidedAtOnce()
    {
        var notice = MatchNotice.DetectedSkipped(_id, _own, _other, _user, MatchNoticeSource.Ai, 90, MatchSkipReason.OptedOut, _now);

        notice.State.ShouldBe(MatchNoticeState.Skipped);
        notice.SkipReason.ShouldBe(MatchSkipReason.OptedOut);
        notice.DecidedAt.ShouldBe(_now);
        notice.QueuedAt.ShouldBeNull();
    }

    [Fact]
    public void Queue_SetsQueuedAndDecidedAt()
    {
        var notice = Pending();

        notice.Queue(_now.AddMinutes(1));

        notice.State.ShouldBe(MatchNoticeState.Queued);
        notice.QueuedAt.ShouldBe(_now.AddMinutes(1));
        notice.DecidedAt.ShouldBe(_now.AddMinutes(1));
    }

    [Fact]
    public void Skip_AfterQueue_Throws()
    {
        var notice = Pending();
        notice.Queue(_now);

        Should.Throw<InvalidOperationException>(() => notice.Skip(MatchSkipReason.Expired, _now));
    }

    [Fact]
    public void Queue_AfterSkip_Throws()
    {
        var notice = Pending();
        notice.Skip(MatchSkipReason.Dismissed, _now);

        Should.Throw<InvalidOperationException>(() => notice.Queue(_now));
        Should.Throw<InvalidOperationException>(() => notice.Skip(MatchSkipReason.Expired, _now));
    }

    [Fact]
    public void Lapse_SkipsWithNoLongerStrong()
    {
        var notice = Pending();

        notice.Lapse(_now);

        notice.SkipReason.ShouldBe(MatchSkipReason.NoLongerStrong);
    }

    [Fact]
    public void SkipReasonCodes_AreStable()
    {
        ((byte)MatchSkipReason.Baseline).ShouldBe((byte)1);
        ((byte)MatchSkipReason.NotEligible).ShouldBe((byte)2);
        ((byte)MatchSkipReason.RecipientUnverified).ShouldBe((byte)3);
        ((byte)MatchSkipReason.RecipientErased).ShouldBe((byte)4);
        ((byte)MatchSkipReason.OptedOut).ShouldBe((byte)5);
        ((byte)MatchSkipReason.Dismissed).ShouldBe((byte)6);
        ((byte)MatchSkipReason.ChipHold).ShouldBe((byte)7);
        ((byte)MatchSkipReason.NoLongerStrong).ShouldBe((byte)8);
        ((byte)MatchSkipReason.Expired).ShouldBe((byte)9);
    }

    [Fact]
    public void DetectedPending_SameListingOnBothSides_Throws() =>
        Should.Throw<ArgumentException>(() => MatchNotice.DetectedPending(_id, _own, _own, _user, MatchNoticeSource.Ai, 90, _now));

    [Fact]
    public void DetectedPending_ScoreOutOfRange_Throws() =>
        Should.Throw<ArgumentOutOfRangeException>(() => MatchNotice.DetectedPending(_id, _own, _other, _user, MatchNoticeSource.Ai, 101, _now));

    [Fact]
    public void CreateMatch_NeedsANotice_AndHasNoRequestOrCounterpart()
    {
        var item = EmailOutboxItem.CreateMatch(_id, EmailKind.MatchAi, _own, _user, _now);

        item.MatchNoticeId.ShouldBe(_own);
        item.ContactRequestId.ShouldBeNull();
        item.CounterpartUserId.ShouldBeNull();
        item.RecipientUserId.ShouldBe(_user);
        item.IsDue(_now).ShouldBeTrue();
    }

    [Fact]
    public void CreateMatch_RejectsAContactKindOrEmptyIds()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => EmailOutboxItem.CreateMatch(_id, EmailKind.ContactRequested, _own, _user, _now));
        Should.Throw<ArgumentException>(() => EmailOutboxItem.CreateMatch(_id, EmailKind.MatchChip, Guid.Empty, _user, _now));
        Should.Throw<ArgumentException>(() => EmailOutboxItem.CreateMatch(_id, EmailKind.MatchChip, _own, Guid.Empty, _now));
    }

    [Fact]
    public void Create_ForAMatchKind_Throws() =>
        Should.Throw<ArgumentException>(() => EmailOutboxItem.Create(_id, EmailKind.MatchChip, _user, null, _own, _now));

    [Fact]
    public void Author_AiMatchEmails_DefaultsOn_AndSameValueChangesNothing()
    {
        var author = Author.Create(_user, "a@example.com", _now);
        author.AiMatchEmails.ShouldBeTrue();
        author.EmailVerified.ShouldBeFalse();

        author.SetAiMatchEmails(true, _now.AddHours(1));
        author.AiMatchEmailsChangedAt.ShouldBeNull();
        author.UpdatedAt.ShouldBe(_now);

        author.SetAiMatchEmails(false, _now.AddHours(2));
        author.AiMatchEmails.ShouldBeFalse();
        author.AiMatchEmailsChangedAt.ShouldBe(_now.AddHours(2));
    }

    [Fact]
    public void Author_Refresh_KeepsTheChoice_AndTakesTheVerification()
    {
        var author = Author.Create(_user, "a@example.com", _now);
        author.SetAiMatchEmails(false, _now);

        author.Refresh("b@example.com", true, _now.AddDays(1));

        author.AiMatchEmails.ShouldBeFalse();
        author.EmailVerified.ShouldBeTrue();
        author.Email.ShouldBe("b@example.com");
    }

    [Fact]
    public void Author_Erased_RefusesTheChoice()
    {
        var author = Author.CreateErased(_user, _now);

        Should.Throw<AccountErasedException>(() => author.SetAiMatchEmails(false, _now));
        Should.Throw<AccountErasedException>(() => author.Refresh("a@example.com", true, _now));
        author.SetEmailVerified(true, _now);
        author.EmailVerified.ShouldBeFalse();
    }
}
