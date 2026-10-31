using Auth.Infrastructure.Audit;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;

namespace Auth.UnitTests.Audit;

/// <summary>
/// The deletion confirmation audit entries 1701-1703, the operational lines 3701-3706 and the metrics (FEAT-012 T4). Every line carries the
/// pseudonymous former user id, counts, ages and provider codes only: no address, no subject, no text.
/// </summary>
public sealed class DeletionConfirmationAuditTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly AuditHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    private ILogger Operational => _harness.LoggerFactory.CreateLogger("AIAnimalFind.Auth.DeletionConfirmations");

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S1")]
    public void Sent_Logs1701AtInformation_AndCounts()
    {
        using var counter = _harness.Collect("auth.deletion_confirmation.sent");

        _harness.Audit.DeletionConfirmationSent(_user, attempts: 2, delayMinutes: 7);

        var record = _harness.Logs.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1701);
        record.Level.ShouldBe(LogLevel.Information);
        record.Message.ShouldBe($"Deletion confirmation e-mail accepted by the provider. UserId={_user} Attempts=2 DelayMinutes=7");
        counter.GetMeasurementSnapshot().ShouldHaveSingleItem().Value.ShouldBe(1);
    }

    [Theory]
    [Trait("AC", "FEAT-012/US-1/S7")]
    [InlineData(DeletionConfirmationGiveUpReason.SendWindowElapsed)]
    [InlineData(DeletionConfirmationGiveUpReason.ErasureNotCompleted)]
    public void GivenUp_Logs1702AtError_WithTheReason_AndCountsByReason(DeletionConfirmationGiveUpReason reason)
    {
        using var counter = _harness.Collect("auth.deletion_confirmation.given_up");

        _harness.Audit.DeletionConfirmationGivenUp(_user, attempts: 5, lastFailure: "ServiceUnavailable", reason);

        var record = _harness.Logs.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1702);
        record.Level.ShouldBe(LogLevel.Error);
        record.Message.ShouldBe($"Deletion confirmation e-mail given up; the address was deleted without a mail. UserId={_user} Attempts=5 LastFailure=ServiceUnavailable Reason={reason}");
        var measurement = counter.GetMeasurementSnapshot().ShouldHaveSingleItem();
        measurement.Tags.Count.ShouldBe(1);
        measurement.Tags["reason"].ShouldBe(reason.ToString());
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S10")]
    public void GivenUp_WithoutAFailure_SaysNone()
    {
        _harness.Audit.DeletionConfirmationGivenUp(_user, attempts: 0, lastFailure: null, DeletionConfirmationGiveUpReason.ErasureNotCompleted);

        _harness.Logs.GetSnapshot().ShouldHaveSingleItem().Message.ShouldContain("LastFailure=none");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S8")]
    public void Rejected_Logs1703AtWarning_AndCounts()
    {
        using var counter = _harness.Collect("auth.deletion_confirmation.rejected");

        _harness.Audit.DeletionConfirmationRejected(_user, attempts: 1, code: "InvalidRecipient");

        var record = _harness.Logs.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1703);
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldBe($"Deletion confirmation e-mail rejected by the provider for good; the address was deleted. UserId={_user} Attempts=1 Code=InvalidRecipient");
        counter.GetMeasurementSnapshot().ShouldHaveSingleItem().Value.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-2/S1")]
    public void CapturedAndThrottled_AreCountedWithoutAnyTag_AndWriteNoLogLine()
    {
        using var captured = _harness.Collect("auth.deletion_confirmation.captured");
        using var throttled = _harness.Collect("auth.deletion_confirmation.throttled");

        _harness.Audit.DeletionConfirmationCaptured();
        _harness.Audit.DeletionConfirmationThrottled();

        captured.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags.Count.ShouldBe(0);
        throttled.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags.Count.ShouldBe(0);
        _harness.Logs.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-2/S1")]
    public void Gauges_ReportTheLastPass_ByStateAndAge()
    {
        using var pending = new MetricCollector<int>(_harness.MeterFactory, AuthMetrics.MeterName, "auth.deletion_confirmation.pending");
        using var age = new MetricCollector<long>(_harness.MeterFactory, AuthMetrics.MeterName, "auth.deletion_confirmation.oldest_due_age_seconds");

        _harness.Audit.SetDeletionConfirmationPending(due: 3, waitingForErasure: 5, oldestDueAgeSeconds: 120);
        pending.RecordObservableInstruments();
        age.RecordObservableInstruments();

        var byState = pending.GetMeasurementSnapshot().ToDictionary(m => (string)m.Tags["state"]!, m => m.Value);
        byState.ShouldBe(new Dictionary<string, int> { ["due"] = 3, ["waiting_for_erasure"] = 5 });
        pending.GetMeasurementSnapshot().ShouldAllBe(m => m.Tags.Count == 1);
        age.LastMeasurement!.Value.ShouldBe(120);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S4")]
    public void OperationalLines_CarryTheDocumentedIdLevelAndFields()
    {
        DeletionConfirmationLog.CaptureSkipped(Operational, _user);
        DeletionConfirmationLog.SendFailedTransiently(Operational, _user, attempt: 3, code: "Timeout", nextAttemptInSeconds: 900);
        DeletionConfirmationLog.Throttled(Operational, _user, retryAfterSeconds: 60);
        DeletionConfirmationLog.PassSummary(Operational, LogLevel.Warning, pendingDue: 2, waitingForErasure: 1, oldestDueAgeMinutes: 75);
        DeletionConfirmationLog.DataAccessFailed(Operational, "SqlException");
        DeletionConfirmationLog.CaptureDisabled(Operational);

        var records = _harness.Logs.GetSnapshot();
        records.Select(record => (record.Id.Id, record.Level)).ShouldBe(
        [
            (3701, LogLevel.Debug),
            (3702, LogLevel.Warning),
            (3703, LogLevel.Information),
            (3704, LogLevel.Warning),
            (3705, LogLevel.Warning),
            (3706, LogLevel.Information),
        ]);
        records[0].Message.ShouldBe($"No deletion confirmation stored: the account had no confirmed e-mail address. UserId={_user}");
        records[1].Message.ShouldBe($"A deletion confirmation e-mail failed temporarily. UserId={_user} Attempt=3 Code=Timeout NextAttemptInSeconds=900");
        records[2].Message.ShouldBe($"The mail provider asked to slow down; deletion confirmations wait. UserId={_user} RetryAfterSeconds=60");
        records[3].Message.ShouldBe("Deletion confirmations: 2 due, 1 waiting for the erasure; the oldest due one has waited 75 minutes.");
        records[4].Message.ShouldContain("ExceptionType=SqlException");
        records[5].Message.ShouldBe("Deletion confirmation e-mails are disabled by configuration; no address is stored for new deletions.");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S11")]
    public void EveryConfirmationLine_HasNoAddressNoMaskedAddressNoClientIpAndNoSubject()
    {
        _harness.Audit.DeletionConfirmationSent(_user, 1, 1);
        _harness.Audit.DeletionConfirmationGivenUp(_user, 1, "Timeout", DeletionConfirmationGiveUpReason.SendWindowElapsed);
        _harness.Audit.DeletionConfirmationRejected(_user, 1, "InvalidRecipient");
        DeletionConfirmationLog.CaptureSkipped(Operational, _user);
        DeletionConfirmationLog.SendFailedTransiently(Operational, _user, 1, "Timeout", 60);
        DeletionConfirmationLog.Throttled(Operational, _user, 60);
        DeletionConfirmationLog.PassSummary(Operational, LogLevel.Information, 0, 0, 0);

        var records = _harness.Logs.GetSnapshot();
        records.Count.ShouldBe(7);
        foreach (var record in records)
        {
            record.Message.ShouldNotContain("@");
            record.Message.ShouldNotContain("MaskedEmail");
            record.Message.ShouldNotContain(AuditHarness.ClientIp);
            record.Message.ShouldNotContain("account was deleted", Case.Insensitive);
            record.StructuredState!.Select(pair => pair.Key).ShouldNotContain(key => key.Contains("Email", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-012/NFR-Privacy")]
    public void TheNewIds_AreUnusedElsewhere_InTheAuthService()
    {
        var typeAudit = typeof(AuthAudit).Assembly;
        var ids = typeAudit.GetTypes()
            .SelectMany(type => type.GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
            .SelectMany(method => method.GetCustomAttributes(typeof(LoggerMessageAttribute), inherit: false).Cast<LoggerMessageAttribute>())
            .Select(attribute => attribute.EventId)
            .ToList();

        ids.Count.ShouldBe(ids.Distinct().Count(), "every log event id in Auth is unique");
        ids.ShouldContain(1701);
        ids.ShouldContain(1702);
        ids.ShouldContain(1703);
        ids.Where(id => id is >= 3701 and <= 3706).Order().ShouldBe([3701, 3702, 3703, 3704, 3705, 3706]);
    }
}
