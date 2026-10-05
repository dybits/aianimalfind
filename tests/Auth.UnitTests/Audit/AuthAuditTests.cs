using Auth.Infrastructure.Audit;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;

namespace Auth.UnitTests.Audit;

public sealed class AuthAuditTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid _session = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private const string Email = "anna.k@example.com";

    private readonly AuditHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Fact]
    [Trait("AC", "BR-11")]
    public void UserRegistered_Logged_HasEventId1001UserIdMaskedEmailAndIp()
    {
        _harness.Audit.UserRegistered(_user, Email);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1001);
        record.Level.ShouldBe(LogLevel.Information);
        record.Category.ShouldBe("AIAnimalFind.Auth.Audit");
        record.Message.ShouldContain(_user.ToString());
        record.Message.ShouldContain("a***@example.com");
        record.Message.ShouldContain(AuditHarness.ClientIp);
        record.Message.ShouldNotContain(Email);
    }

    [Fact]
    [Trait("AC", "BR-11")]
    public void RegistrationRejectedDuplicate_Logged_HasEventId1002AndNoFullEmail()
    {
        _harness.Audit.RegistrationRejectedDuplicate(Email);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1002);
        record.Message.ShouldNotContain(Email);
        record.Message.ShouldContain("a***@example.com");
    }

    [Fact]
    [Trait("AC", "BR-11")]
    public void LoginSucceeded_Logged_HasEventId1101()
    {
        _harness.Audit.LoginSucceeded(_user, Email, _session);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1101);
        record.Message.ShouldContain(_session.ToString());
    }

    [Theory]
    [InlineData(LoginFailureReason.UnknownEmail)]
    [InlineData(LoginFailureReason.LockedOut)]
    [InlineData(LoginFailureReason.WrongPassword)]
    [Trait("AC", "BR-11")]
    public void LoginFailed_Logged_HasEventId1102TheReasonAndAWarning(LoginFailureReason reason)
    {
        _harness.Audit.LoginFailed(null, Email, reason);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1102);
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldContain(reason.ToString());
        record.Message.ShouldNotContain(Email);
    }

    [Fact]
    [Trait("AC", "BR-11")]
    public void AccountLockedOut_Logged_HasEventId1103()
    {
        _harness.Audit.AccountLockedOut(_user, Email);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1103);
        record.Level.ShouldBe(LogLevel.Warning);
    }

    [Fact]
    [Trait("AC", "BR-11")]
    public void RefreshEvents_Logged_HaveEventIds1201To1203AndReuseIsAWarning()
    {
        _harness.Audit.RefreshSucceeded(_user, _session);
        _harness.Audit.RefreshRejected("NotFound");
        _harness.Audit.RefreshReuseDetected(_user, _session);

        var records = _harness.AuditRecords;
        records.Select(record => record.Id.Id).ShouldBe([1201, 1202, 1203]);
        records[2].Level.ShouldBe(LogLevel.Warning);
        records[2].Message.ShouldContain(_session.ToString());
    }

    [Fact]
    [Trait("AC", "BR-11")]
    public void Logout_Logged_HasEventId1301()
    {
        _harness.Audit.Logout(_user, _session);

        _harness.AuditRecords.ShouldHaveSingleItem().Id.Id.ShouldBe(1301);
    }

    [Fact]
    [Trait("AC", "BR-11")]
    public void AnyEvent_WithoutAnEmail_LogsAMaskInsteadOfFailing()
    {
        _harness.Audit.LoginFailed(null, null, LoginFailureReason.UnknownEmail);

        _harness.AuditRecords.ShouldHaveSingleItem().Message.ShouldContain("***");
    }

    [Fact]
    [Trait("AC", "NFR-Observability")]
    public void Events_Raised_IncrementTheDocumentedCounters()
    {
        using var registrations = _harness.Collect("auth.registrations");
        using var logins = _harness.Collect("auth.logins");
        using var lockouts = _harness.Collect("auth.lockouts");
        using var refreshes = _harness.Collect("auth.refresh");
        using var reuses = _harness.Collect("auth.refresh_reuse");

        _harness.Audit.UserRegistered(_user, Email);
        _harness.Audit.LoginSucceeded(_user, Email, _session);
        _harness.Audit.LoginFailed(_user, Email, LoginFailureReason.WrongPassword);
        _harness.Audit.AccountLockedOut(_user, Email);
        _harness.Audit.RefreshSucceeded(_user, _session);
        _harness.Audit.RefreshRejected("NotFound");
        _harness.Audit.RefreshReuseDetected(_user, _session);

        registrations.GetMeasurementSnapshot().Sum(measurement => measurement.Value).ShouldBe(1);
        logins.GetMeasurementSnapshot().Sum(measurement => measurement.Value).ShouldBe(2);
        logins.GetMeasurementSnapshot().Select(m => m.Tags["result"]).ShouldBe(["success", "failure"]);
        lockouts.GetMeasurementSnapshot().Sum(measurement => measurement.Value).ShouldBe(1);
        refreshes.GetMeasurementSnapshot().Select(m => m.Tags["result"]).ShouldBe(["success", "rejected"]);
        reuses.GetMeasurementSnapshot().Sum(measurement => measurement.Value).ShouldBe(1);
    }
}
