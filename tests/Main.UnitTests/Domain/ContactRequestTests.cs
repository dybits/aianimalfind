using Main.Domain;
using Main.Domain.ContactRequests;

namespace Main.UnitTests.Domain;

/// <summary>The contact request aggregate (FEAT-011 T10): creation rules, every transition, the exact expiry minute.</summary>
public sealed class ContactRequestTests
{
    private static readonly Guid _id = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid _target = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid _author = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid _requester = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    private static readonly Guid _own1 = Guid.Parse("22222222-0000-0000-0000-000000000001");
    private static readonly Guid _own2 = Guid.Parse("22222222-0000-0000-0000-000000000002");
    private static readonly Guid _own3 = Guid.Parse("22222222-0000-0000-0000-000000000003");
    private static readonly Guid _own4 = Guid.Parse("22222222-0000-0000-0000-000000000004");
    private static readonly DateTimeOffset _now = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan _week = TimeSpan.FromDays(7);

    private static ContactRequest Open(ContactRequestOrigin origin = ContactRequestOrigin.ListingContact, params Guid[] attached) =>
        ContactRequest.Create(_id, origin, _target, _author, _requester, attached.Length == 0 ? [_own1] : attached, 1, _now, _week);

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void Create_StartsOpen_WithConsentAndExpiryAWeekAhead()
    {
        var request = Open(attached: [_own1, _own2]);

        request.Id.ShouldBe(_id);
        request.Status.ShouldBe(ContactRequestStatus.Open);
        request.TargetListingId.ShouldBe(_target);
        request.AuthorId.ShouldBe(_author);
        request.RequesterId.ShouldBe(_requester);
        request.CreatedAt.ShouldBe(_now);
        request.ExpiresAt.ShouldBe(_now + _week);
        request.RequesterConsentVersion.ShouldBe((byte)1);
        request.ClosedAt.ShouldBeNull();
        request.AcceptedAt.ShouldBeNull();
        request.CancelReason.ShouldBeNull();
        request.Attachments.Select(attachment => (attachment.ListingId, attachment.Position)).ShouldBe([(_own1, (byte)0), (_own2, (byte)1)]);
        request.Attachments.ShouldAllBe(attachment => attachment.ContactRequestId == _id);
    }

    [Theory]
    [InlineData(ContactRequestOrigin.ListingContact)]
    [InlineData(ContactRequestOrigin.MatchConfirmation)]
    [Trait("AC", "FEAT-011/US-3")]
    public void Create_EveryOrigin_BehavesTheSame(ContactRequestOrigin origin)
    {
        var request = Open(origin);

        request.Origin.ShouldBe(origin);
        request.Accept(_now.AddDays(1)).ShouldBeTrue();
        request.Status.ShouldBe(ContactRequestStatus.Accepted);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void Create_ThreeAttachments_AreAllowed()
    {
        Open(attached: [_own1, _own2, _own3]).Attachments.Count.ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void Create_NoAttachment_IsRefused()
    {
        var exception = Should.Throw<DomainException>(() =>
            ContactRequest.Create(_id, ContactRequestOrigin.ListingContact, _target, _author, _requester, [], 1, _now, _week));

        (exception.Field, exception.Code).ShouldBe(("attachments", DomainErrorCodes.AttachmentsRequired));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void Create_AnEmptyAttachmentId_IsRefusedAsMissing()
    {
        var exception = Should.Throw<DomainException>(() =>
            ContactRequest.Create(_id, ContactRequestOrigin.ListingContact, _target, _author, _requester, [Guid.Empty], 1, _now, _week));

        exception.Code.ShouldBe(DomainErrorCodes.AttachmentsRequired);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void Create_FourAttachments_AreTooMany()
    {
        var exception = Should.Throw<DomainException>(() => Open(attached: [_own1, _own2, _own3, _own4]));

        exception.Code.ShouldBe(DomainErrorCodes.AttachmentsTooMany);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void Create_ADuplicateAttachment_IsRefused()
    {
        var exception = Should.Throw<DomainException>(() => Open(attached: [_own1, _own1]));

        exception.Code.ShouldBe(DomainErrorCodes.AttachmentsDuplicate);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void Create_ConsentVersionZero_IsRefused()
    {
        var exception = Should.Throw<DomainException>(() =>
            ContactRequest.Create(_id, ContactRequestOrigin.ListingContact, _target, _author, _requester, [_own1], 0, _now, _week));

        (exception.Field, exception.Code).ShouldBe(("consentVersion", DomainErrorCodes.ConsentVersionUnknown));
    }

    [Fact]
    public void Create_SamePersonOnBothSides_IsRefused()
    {
        Should.Throw<ArgumentException>(() =>
            ContactRequest.Create(_id, ContactRequestOrigin.ListingContact, _target, _requester, _requester, [_own1], 1, _now, _week));
    }

    [Fact]
    public void Create_EmptyIdsUnknownOriginOrNoLifetime_AreProgrammingErrors()
    {
        Should.Throw<ArgumentException>(() =>
            ContactRequest.Create(Guid.Empty, ContactRequestOrigin.ListingContact, _target, _author, _requester, [_own1], 1, _now, _week));
        Should.Throw<ArgumentOutOfRangeException>(() =>
            ContactRequest.Create(_id, (ContactRequestOrigin)9, _target, _author, _requester, [_own1], 1, _now, _week));
        Should.Throw<ArgumentOutOfRangeException>(() =>
            ContactRequest.Create(_id, ContactRequestOrigin.ListingContact, _target, _author, _requester, [_own1], 1, _now, TimeSpan.Zero));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void Accept_FromOpen_StoresTheAuthorsConsentTime()
    {
        var request = Open();
        var at = _now.AddHours(3);

        request.Accept(at).ShouldBeTrue();

        request.Status.ShouldBe(ContactRequestStatus.Accepted);
        request.AcceptedAt.ShouldBe(at);
        request.ClosedAt.ShouldBe(at);
        request.CancelReason.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void Decline_FromOpen_Closes()
    {
        var request = Open();

        request.Decline(_now.AddHours(1)).ShouldBeTrue();

        request.Status.ShouldBe(ContactRequestStatus.Declined);
        request.ClosedAt.ShouldBe(_now.AddHours(1));
        request.AcceptedAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void Cancel_FromOpen_StoresTheReason()
    {
        var request = Open();

        request.Cancel(CancelReason.TargetUnavailable, _now.AddHours(2)).ShouldBeTrue();

        request.Status.ShouldBe(ContactRequestStatus.Cancelled);
        request.CancelReason.ShouldBe(CancelReason.TargetUnavailable);
        request.ClosedAt.ShouldBe(_now.AddHours(2));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void Withdraw_FromOpen_IsACancellationWithReasonWithdrawn()
    {
        var request = Open();

        request.Withdraw(_now.AddMinutes(5)).ShouldBeTrue();

        request.Status.ShouldBe(ContactRequestStatus.Cancelled);
        request.CancelReason.ShouldBe(CancelReason.Withdrawn);
    }

    [Fact]
    public void Cancel_UnknownReason_IsAProgrammingError()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => Open().Cancel((CancelReason)9, _now));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void Expire_AtTheExpiryMinute_StoresTheExpiryTimeAsClosedAt()
    {
        var request = Open();

        request.Expire(request.ExpiresAt.AddHours(3)).ShouldBeTrue();

        request.Status.ShouldBe(ContactRequestStatus.Expired);
        request.ClosedAt.ShouldBe(request.ExpiresAt);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void Expire_OneTickBeforeTheExpiry_DoesNothing()
    {
        var request = Open();

        request.Expire(request.ExpiresAt.AddTicks(-1)).ShouldBeFalse();

        request.Status.ShouldBe(ContactRequestStatus.Open);
        request.ClosedAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void EffectiveStatus_FlipsToExpiredExactlyAtTheExpiryMinute()
    {
        var request = Open();

        request.EffectiveStatus(request.ExpiresAt.AddTicks(-1)).ShouldBe(ContactRequestStatus.Open);
        request.EffectiveStatus(request.ExpiresAt).ShouldBe(ContactRequestStatus.Expired);
        request.IsOpenAt(request.ExpiresAt.AddTicks(-1)).ShouldBeTrue();
        request.IsOpenAt(request.ExpiresAt).ShouldBeFalse();
        request.Status.ShouldBe(ContactRequestStatus.Open);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void Transitions_OnAnOverdueOpenRequest_AreNoOps()
    {
        var request = Open();
        var late = request.ExpiresAt;

        request.Accept(late).ShouldBeFalse();
        request.Decline(late).ShouldBeFalse();
        request.Withdraw(late).ShouldBeFalse();
        request.Cancel(CancelReason.TargetUnavailable, late).ShouldBeFalse();

        request.Status.ShouldBe(ContactRequestStatus.Open);
        request.AcceptedAt.ShouldBeNull();
        request.ClosedAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void AnAnsweredRequest_IsFinal_EveryLaterTransitionIsANoOp()
    {
        var accepted = Open();
        accepted.Accept(_now.AddHours(1));
        var declined = Open();
        declined.Decline(_now.AddHours(1));
        var cancelled = Open();
        cancelled.Withdraw(_now.AddHours(1));
        var expired = Open();
        expired.Expire(expired.ExpiresAt);

        foreach (var request in new[] { accepted, declined, cancelled, expired })
        {
            var status = request.Status;
            var closedAt = request.ClosedAt;

            request.Accept(_now.AddHours(2)).ShouldBeFalse();
            request.Decline(_now.AddHours(2)).ShouldBeFalse();
            request.Expire(_now.AddDays(30)).ShouldBeFalse();
            request.Withdraw(_now.AddHours(2)).ShouldBeFalse();
            request.Cancel(CancelReason.AttachmentsUnavailable, _now.AddHours(2)).ShouldBeFalse();

            request.Status.ShouldBe(status);
            request.ClosedAt.ShouldBe(closedAt);
        }
    }

    [Fact]
    public void EffectiveStatus_OfAnEndedRequest_IsTheStoredStatus()
    {
        var request = Open();
        request.Decline(_now.AddHours(1));

        request.EffectiveStatus(_now.AddDays(30)).ShouldBe(ContactRequestStatus.Declined);
    }
}
