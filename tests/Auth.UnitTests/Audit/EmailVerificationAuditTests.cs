using Auth.Infrastructure.Audit;
using Auth.Infrastructure.EmailVerification;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;

namespace Auth.UnitTests.Audit;

/// <summary>The e-mail verification audit entries 1801-1804 and their metrics (FEAT-013 T4): user id and codes only.</summary>
public sealed class EmailVerificationAuditTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly AuditHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Theory]
    [Trait("AC", "FEAT-013/US-5/S1")]
    [InlineData(EmailVerificationOrigin.Registration, EmailVerificationIssueOutcome.Sent, "registration", "sent")]
    [InlineData(EmailVerificationOrigin.Resend, EmailVerificationIssueOutcome.BudgetExhausted, "resend", "budget_exhausted")]
    [InlineData(EmailVerificationOrigin.Registration, EmailVerificationIssueOutcome.ProviderThrottled, "registration", "provider_throttled")]
    [InlineData(EmailVerificationOrigin.Resend, EmailVerificationIssueOutcome.ProviderFailed, "resend", "provider_failed")]
    [InlineData(EmailVerificationOrigin.Resend, EmailVerificationIssueOutcome.Timeout, "resend", "timeout")]
    public void Issued_Logs1801_AndCountsWithOriginAndOutcomeOnly(EmailVerificationOrigin origin, EmailVerificationIssueOutcome outcome, string originTag, string outcomeTag)
    {
        using var counter = _harness.Collect("auth.email_verification.issued");

        _harness.Audit.EmailVerificationIssued(_user, origin, outcome);

        var record = _harness.Logs.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1801);
        record.Level.ShouldBe(LogLevel.Information);
        record.Message.ShouldStartWith($"Verification link issued. UserId={_user} Origin={origin} Outcome={outcome}");
        var measurement = counter.GetMeasurementSnapshot().ShouldHaveSingleItem();
        measurement.Value.ShouldBe(1);
        measurement.Tags.Keys.ShouldBe(["origin", "outcome"], ignoreOrder: true);
        measurement.Tags["origin"].ShouldBe(originTag);
        measurement.Tags["outcome"].ShouldBe(outcomeTag);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-5/S1")]
    public void Verified_Logs1802_AndCountsVerified()
    {
        using var counter = _harness.Collect("auth.email_verification.confirmed");

        _harness.Audit.EmailVerified(_user);

        var record = _harness.Logs.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1802);
        record.Message.ShouldStartWith($"E-mail address verified. UserId={_user}");
        var measurement = counter.GetMeasurementSnapshot().ShouldHaveSingleItem();
        measurement.Tags.Keys.ShouldBe(["result"]);
        measurement.Tags["result"].ShouldBe("verified");
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-5/S1")]
    [InlineData(EmailVerificationConfirmResult.AlreadyVerified, "already_verified")]
    [InlineData(EmailVerificationConfirmResult.Expired, "expired")]
    [InlineData(EmailVerificationConfirmResult.NoLongerValid, "no_longer_valid")]
    [InlineData(EmailVerificationConfirmResult.Invalid, "invalid")]
    public void Rejected_Logs1803_AndCountsByResult(EmailVerificationConfirmResult reason, string tag)
    {
        using var counter = _harness.Collect("auth.email_verification.confirmed");

        _harness.Audit.EmailVerificationRejected(reason, reason == EmailVerificationConfirmResult.Invalid ? null : _user);

        var record = _harness.Logs.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1803);
        record.Message.ShouldStartWith($"Verification link rejected. Reason={reason}");
        var measurement = counter.GetMeasurementSnapshot().ShouldHaveSingleItem();
        measurement.Tags.Keys.ShouldBe(["result"]);
        measurement.Tags["result"].ShouldBe(tag);
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-5/S1")]
    [InlineData(EmailVerificationResendRefusal.Cooldown, "cooldown")]
    [InlineData(EmailVerificationResendRefusal.HourlyLimit, "hourly_limit")]
    [InlineData(EmailVerificationResendRefusal.DailyCap, "daily_cap")]
    [InlineData(EmailVerificationResendRefusal.BudgetReserve, "budget_reserve")]
    public void ResendRefused_Logs1804_AndCountsByReason(EmailVerificationResendRefusal reason, string tag)
    {
        using var counter = _harness.Collect("auth.email_verification.resend_refused");

        _harness.Audit.EmailVerificationResendRefused(_user, reason);

        var record = _harness.Logs.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1804);
        record.Message.ShouldStartWith($"Verification resend refused. UserId={_user} Reason={reason}");
        var measurement = counter.GetMeasurementSnapshot().ShouldHaveSingleItem();
        measurement.Tags.Keys.ShouldBe(["reason"]);
        measurement.Tags["reason"].ShouldBe(tag);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-5/S1")]
    public void OperationalLines_3801To3812_HaveTheirIdsAndLevels_AndCarryOnlyIdsAndCodes()
    {
        var logger = _harness.LoggerFactory.CreateLogger("AIAnimalFind.Auth.EmailVerification");
        const string secretCode = "ProviderCode";

        EmailVerificationLog.Issued(logger, _user, EmailVerificationOrigin.Resend, EmailVerificationIssueOutcome.Sent);
        EmailVerificationLog.BudgetExhausted(logger, _user, EmailVerificationOrigin.Registration);
        EmailVerificationLog.ProviderThrottled(logger, _user, 30);
        EmailVerificationLog.ProviderFailed(logger, _user, secretCode);
        EmailVerificationLog.SendTimedOut(logger, _user);
        EmailVerificationLog.Confirmed(logger, _user);
        EmailVerificationLog.AlreadyVerified(logger, _user);
        EmailVerificationLog.Rejected(logger, EmailVerificationConfirmResult.Expired);
        EmailVerificationLog.ResendRefused(logger, _user, EmailVerificationResendRefusal.Cooldown);
        EmailVerificationLog.StoreFailed(logger, "issue", "SqlException");
        EmailVerificationLog.ConcurrencyRetry(logger);
        EmailVerificationLog.MailPathFailed(logger, _user, "InvalidOperationException");

        var records = _harness.Logs.GetSnapshot();
        records.Select(record => record.Id.Id).ShouldBe([3801, 3802, 3803, 3804, 3805, 3806, 3807, 3808, 3809, 3810, 3811, 3812]);
        records.Single(record => record.Id.Id == 3804).Level.ShouldBe(LogLevel.Warning);
        records.Single(record => record.Id.Id == 3810).Level.ShouldBe(LogLevel.Error);
        records.Single(record => record.Id.Id == 3811).Level.ShouldBe(LogLevel.Debug);
        records.Single(record => record.Id.Id == 3804).Message.ShouldBe($"The verification mail could not be sent. UserId={_user} Code={secretCode}");
    }
}
