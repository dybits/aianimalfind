using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Erasure;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;

namespace Auth.UnitTests.Audit;

/// <summary>The deletion audit entries 1601-1603 and 3601-3602 carry the pseudonymous user id only: no email (masked or not), no token, no password (FEAT-010).</summary>
public sealed class AccountDeletionAuditTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly AuditHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Privacy")]
    public void AccountDeleted_LogsTheIdMethodAdminFlagAndDataErasure_AndCountsByMethod()
    {
        using var counter = _harness.Collect("auth.account.deleted");

        _harness.Audit.AccountDeleted(_user, ReauthenticationMethod.ConfirmationWord, wasAdmin: true, DataErasureState.Pending);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1601);
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldBe($"Account deleted by its owner. UserId={_user} Method=ConfirmationWord WasAdmin=True DataErasure=Pending ClientIp={AuditHarness.ClientIp}");
        counter.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["method"].ShouldBe("confirmation_word");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Privacy")]
    public void AccountDeletionRefused_LogsTheIdAndTheReasonOnly()
    {
        _harness.Audit.AccountDeletionRefused(_user, DeletionRefusalReason.ReauthenticationFailed);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1602);
        record.Message.ShouldBe($"Account deletion refused. UserId={_user} Reason=ReauthenticationFailed ClientIp={AuditHarness.ClientIp}");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Privacy")]
    public void EveryDeletionEvent_HasNoEmailNoMaskedEmailNoTokenAndNoPassword()
    {
        _harness.Audit.AccountDeleted(_user, ReauthenticationMethod.Password, wasAdmin: false, DataErasureState.Completed);
        _harness.Audit.AccountDeletionRefused(_user, DeletionRefusalReason.LastAdmin);
        _harness.Audit.UserErasureConfirmedByMain(_user, 2);
        _harness.Audit.UserErasureDeliveryFailed(_user, 1, DeliveryFailureKind.Timeout, 60);
        _harness.Audit.UserErasurePending(LogLevel.Warning, 3, 200);

        var records = _harness.Logs.GetSnapshot();
        records.Count.ShouldBe(5);
        records.Select(record => record.Id.Id).ShouldBe([1601, 1602, 1603, 3601, 3602]);
        foreach (var record in records)
        {
            record.Message.ShouldNotContain("@");
            record.Message.ShouldNotContain("MaskedEmail");
            record.Message.ShouldNotContain("Bearer");
            record.Message.ShouldNotContain("Password=", Case.Insensitive);
            record.StructuredState!.Select(pair => pair.Key).ShouldNotContain(key => key.Contains("Email", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Theory]
    [InlineData(LogLevel.Information)]
    [InlineData(LogLevel.Warning)]
    [InlineData(LogLevel.Error)]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void UserErasurePending_UsesTheLevelOfTheCaller(LogLevel level)
    {
        _harness.Audit.UserErasurePending(level, 2, 48);

        var record = _harness.Logs.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(3602);
        record.Level.ShouldBe(level);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void SetErasurePending_IsReportedByTheGauge()
    {
        using var gauge = new Microsoft.Extensions.Diagnostics.Metrics.Testing.MetricCollector<int>(_harness.MeterFactory, AuthMetrics.MeterName, "auth.erasure.pending");

        _harness.Audit.SetErasurePending(4);
        gauge.RecordObservableInstruments();

        gauge.LastMeasurement!.Value.ShouldBe(4);
    }
}
