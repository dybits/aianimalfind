using Main.Domain.Email;

namespace Main.UnitTests.Domain;

/// <summary>The e-mail outbox row (FEAT-011 T6): state transitions, attempt counting, ids only, capped failure code.</summary>
public sealed class EmailOutboxItemTests
{
    private static readonly Guid _message = Guid.Parse("55555555-0000-0000-0000-000000000001");
    private static readonly Guid _recipient = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid _counterpart = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    private static readonly Guid _request = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset _now = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);

    private static EmailOutboxItem Requested() =>
        EmailOutboxItem.Create(_message, EmailKind.ContactRequested, _recipient, null, _request, _now);

    [Fact]
    public void Create_ContactRequested_IsDueAtOnce_WithNoAttemptsAndNoLease()
    {
        var item = Requested();

        item.MessageId.ShouldBe(_message);
        item.Kind.ShouldBe(EmailKind.ContactRequested);
        item.RecipientUserId.ShouldBe(_recipient);
        item.CounterpartUserId.ShouldBeNull();
        item.ContactRequestId.ShouldBe(_request);
        item.CreatedAt.ShouldBe(_now);
        item.NextAttemptAt.ShouldBe(_now);
        item.Attempts.ShouldBe(0);
        item.LockedUntil.ShouldBeNull();
        item.FailedAt.ShouldBeNull();
        item.LastFailure.ShouldBeNull();
        item.IsDue(_now).ShouldBeTrue();
        item.IsDue(_now.AddTicks(-1)).ShouldBeFalse();
    }

    [Fact]
    public void Create_ContactAccepted_NeedsACounterpart()
    {
        var item = EmailOutboxItem.Create(_message, EmailKind.ContactAccepted, _recipient, _counterpart, _request, _now);

        item.CounterpartUserId.ShouldBe(_counterpart);
        Should.Throw<ArgumentException>(() => EmailOutboxItem.Create(_message, EmailKind.ContactAccepted, _recipient, null, _request, _now));
    }

    [Theory]
    [InlineData(EmailKind.ContactRequested)]
    [InlineData(EmailKind.ContactNotAccepted)]
    [InlineData(EmailKind.ContactNotAcceptedNeutral)]
    public void Create_OtherKinds_MustNotHaveACounterpart(EmailKind kind)
    {
        Should.Throw<ArgumentException>(() => EmailOutboxItem.Create(_message, kind, _recipient, _counterpart, _request, _now));
    }

    [Fact]
    public void Create_NeutralKind_HasNoRequest_AndOtherKindsNeedOne()
    {
        var neutral = EmailOutboxItem.Create(_message, EmailKind.ContactNotAcceptedNeutral, _recipient, null, null, _now);

        neutral.ContactRequestId.ShouldBeNull();
        Should.Throw<ArgumentException>(() => EmailOutboxItem.Create(_message, EmailKind.ContactRequested, _recipient, null, null, _now));
        Should.Throw<ArgumentException>(() => EmailOutboxItem.Create(_message, EmailKind.ContactNotAccepted, _recipient, null, null, _now));
    }

    [Fact]
    public void Create_EmptyIdsOrUnknownKind_Throw()
    {
        Should.Throw<ArgumentException>(() => EmailOutboxItem.Create(Guid.Empty, EmailKind.ContactRequested, _recipient, null, _request, _now));
        Should.Throw<ArgumentException>(() => EmailOutboxItem.Create(_message, EmailKind.ContactRequested, Guid.Empty, null, _request, _now));
        Should.Throw<ArgumentException>(() => EmailOutboxItem.Create(_message, EmailKind.ContactRequested, _recipient, null, Guid.Empty, _now));
        Should.Throw<ArgumentOutOfRangeException>(() => EmailOutboxItem.Create(_message, (EmailKind)99, _recipient, null, _request, _now));
    }

    [Fact]
    public void Lease_HidesTheRowUntilTheLeaseRunsOut()
    {
        var item = Requested();

        item.Lease(_now.AddMinutes(2));

        item.LockedUntil.ShouldBe(_now.AddMinutes(2));
        item.IsDue(_now).ShouldBeFalse();
        item.IsDue(_now.AddMinutes(2).AddTicks(-1)).ShouldBeFalse();
        item.IsDue(_now.AddMinutes(2)).ShouldBeTrue();
    }

    [Fact]
    public void MarkAttemptFailed_CountsTheAttempt_SchedulesTheNext_AndReleasesTheLease()
    {
        var item = Requested();
        item.Lease(_now.AddMinutes(2));

        item.MarkAttemptFailed(_now.AddMinutes(5), "http-503");

        item.Attempts.ShouldBe(1);
        item.NextAttemptAt.ShouldBe(_now.AddMinutes(5));
        item.LockedUntil.ShouldBeNull();
        item.LastFailure.ShouldBe("http-503");
        item.FailedAt.ShouldBeNull();
        item.IsDue(_now.AddMinutes(4)).ShouldBeFalse();
        item.IsDue(_now.AddMinutes(5)).ShouldBeTrue();

        item.MarkAttemptFailed(_now.AddHours(1), "http-500");
        item.Attempts.ShouldBe(2);
        item.LastFailure.ShouldBe("http-500");
    }

    [Fact]
    public void Postpone_DoesNotCountAnAttempt()
    {
        var item = Requested();
        item.Lease(_now.AddMinutes(2));

        item.Postpone(_now.AddMinutes(30));

        item.Attempts.ShouldBe(0);
        item.NextAttemptAt.ShouldBe(_now.AddMinutes(30));
        item.LockedUntil.ShouldBeNull();
        item.LastFailure.ShouldBeNull();
    }

    [Fact]
    public void MarkPermanentlyFailed_KeepsTheRowAsARecord_AndItIsNeverDueAgain()
    {
        var item = Requested();
        item.Lease(_now.AddMinutes(2));

        item.MarkPermanentlyFailed(_now.AddSeconds(3), "InvalidRecipient");

        item.FailedAt.ShouldBe(_now.AddSeconds(3));
        item.Attempts.ShouldBe(1);
        item.LastFailure.ShouldBe("InvalidRecipient");
        item.LockedUntil.ShouldBeNull();
        item.IsDue(_now.AddYears(1)).ShouldBeFalse();
    }

    [Fact]
    public void AfterAPermanentFailure_NoTransitionIsAllowed()
    {
        var item = Requested();
        item.MarkPermanentlyFailed(_now, "InvalidRecipient");

        Should.Throw<InvalidOperationException>(() => item.Lease(_now.AddMinutes(1)));
        Should.Throw<InvalidOperationException>(() => item.MarkAttemptFailed(_now.AddMinutes(1), "x"));
        Should.Throw<InvalidOperationException>(() => item.Postpone(_now.AddMinutes(1)));
        Should.Throw<InvalidOperationException>(() => item.MarkPermanentlyFailed(_now, "x"));
    }

    [Fact]
    public void FailureCode_IsCappedAt64Characters_AndMustNotBeBlank()
    {
        var item = Requested();

        item.MarkAttemptFailed(_now.AddMinutes(1), new string('x', 200));

        item.LastFailure!.Length.ShouldBe(EmailOutboxItem.MaxFailureLength);
        Should.Throw<ArgumentException>(() => item.MarkAttemptFailed(_now.AddMinutes(1), " "));
        Should.Throw<ArgumentException>(() => item.MarkPermanentlyFailed(_now, ""));
    }

    [Fact]
    public void TheRowHoldsIdsAndTimesOnly_NoAddressSubjectOrText()
    {
        var properties = typeof(EmailOutboxItem).GetProperties();

        var stringProperties = properties.Where(property => property.PropertyType == typeof(string)).Select(property => property.Name);
        stringProperties.ShouldBe([nameof(EmailOutboxItem.LastFailure)]);
        properties.Select(property => property.Name).ShouldAllBe(name =>
            !name.Contains("Address", StringComparison.OrdinalIgnoreCase)
            && !name.Contains("Mail", StringComparison.OrdinalIgnoreCase)
            && !name.Contains("Subject", StringComparison.OrdinalIgnoreCase)
            && !name.Contains("Body", StringComparison.OrdinalIgnoreCase)
            && !name.Contains("Text", StringComparison.OrdinalIgnoreCase)
            && !name.Contains("Title", StringComparison.OrdinalIgnoreCase));
    }
}
