using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Roles;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;

namespace Auth.UnitTests.Audit;

/// <summary>The role audit events 1501 to 1507, 2301 and 3502, their metrics, and the rule that a failing audit changes no outcome.</summary>
public sealed class RoleAuditTests : IDisposable
{
    private static readonly Guid _actor = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid _target = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private const string Email = "ben@gmail.com";

    private readonly AuditHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S1")]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public void RoleGranted_Logged_HasEventId1501TheActorTheTargetTheRoleAndNoFullEmail()
    {
        _harness.Audit.RoleGranted(_actor, _target, Email, "Moderator");

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1501);
        record.Level.ShouldBe(LogLevel.Information);
        record.Category.ShouldBe("AIAnimalFind.Auth.Audit");
        record.Message.ShouldContain($"ActorId={_actor}");
        record.Message.ShouldContain($"TargetId={_target}");
        record.Message.ShouldContain("Role=Moderator");
        record.Message.ShouldContain("MaskedEmail=b***@gmail.com");
        record.Message.ShouldContain(AuditHarness.ClientIp);
        record.Message.ShouldNotContain(Email);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S1")]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public void RoleRevoked_Logged_HasEventId1502AWarningAndTheNumberOfEndedSessions()
    {
        _harness.Audit.RoleRevoked(_actor, _target, Email, "Admin", sessionsRevoked: 2);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1502);
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldContain("Role=Admin");
        record.Message.ShouldContain("SessionsRevoked=2");
        record.Message.ShouldContain("b***@gmail.com");
        record.Message.ShouldNotContain(Email);
    }

    [Theory]
    [InlineData(RoleRefusalReason.LastAdmin)]
    [InlineData(RoleRefusalReason.NotEligible)]
    [InlineData(RoleRefusalReason.LockTimeout)]
    [Trait("AC", "FEAT-003/US-11/S1")]
    [Trait("AC", "FEAT-003/US-6/S4")]
    public void RoleChangeRefused_Logged_HasEventId1503TheReasonAndTheRole(RoleRefusalReason reason)
    {
        _harness.Audit.RoleChangeRefused(RoleOperation.Revoke, reason, _actor, _target, Email, "Admin");

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1503);
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldContain($"Reason={reason}");
        record.Message.ShouldContain("Eligibility=-");
        record.Message.ShouldContain("Operation=Revoke");
        record.Message.ShouldContain("Role=Admin");
        record.Message.ShouldContain("b***@gmail.com");
        record.Message.ShouldNotContain(Email);
    }

    [Theory]
    [InlineData(StaffEligibility.EmailNotVerified)]
    [InlineData(StaffEligibility.GoogleEmailNotAuthoritative)]
    [Trait("AC", "FEAT-030/NFR-Audit")]
    public void RoleChangeRefused_NotEligible_CarriesTheEligibilityAndNoClearEmail(StaffEligibility eligibility)
    {
        _harness.Audit.RoleChangeRefused(RoleOperation.Grant, RoleRefusalReason.NotEligible, _actor, _target, Email, "Moderator", eligibility);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Message.ShouldContain("Reason=NotEligible");
        record.Message.ShouldContain($"Eligibility={eligibility}");
        record.Message.ShouldNotContain(Email);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S4")]
    [Trait("AC", "FEAT-003/US-11/S2")]
    public void RoleChangeRefused_InvalidRole_NeverLogsTheTextTheCallerSent()
    {
        _harness.Audit.RoleChangeRefused(RoleOperation.Grant, RoleRefusalReason.InvalidRole, _actor, _target, null, "SuperAdmin\r\nInjected=1");

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Message.ShouldContain("Reason=InvalidRole");
        record.Message.ShouldNotContain("SuperAdmin");
        record.Message.ShouldNotContain("Injected");
        record.Message.ShouldContain("Role=-");
        record.Message.ShouldContain("MaskedEmail=***");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S8")]
    [Trait("AC", "FEAT-003/US-6/S9")]
    public void RoleManagementDenied_Logged_HasEventId1504TheActorAndTheTargetOfTheRoute()
    {
        _harness.Audit.RoleManagementDenied(RoleOperation.Grant, _actor, _target, role: null);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1504);
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldContain($"ActorId={_actor}");
        record.Message.ShouldContain($"TargetId={_target}");
        record.Message.ShouldContain("Operation=Grant");
        record.Message.ShouldContain(AuditHarness.ClientIp);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public void RoleManagementDenied_WithoutAnActorOrTarget_StillLogs()
    {
        _harness.Audit.RoleManagementDenied(RoleOperation.Lookup, actorId: null, targetId: null, role: null);

        _harness.AuditRecords.ShouldHaveSingleItem().Id.Id.ShouldBe(1504);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public void BootstrapApplied_Logged_HasEventId1505AWarningTheUserAndTheMaskedEmail()
    {
        _harness.Audit.BootstrapApplied(_actor, "owner@gmail.com");

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1505);
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldContain($"UserId={_actor}");
        record.Message.ShouldContain("o***@gmail.com");
        record.Message.ShouldNotContain("owner@gmail.com");
    }

    [Theory]
    [InlineData(BootstrapIgnoredReason.AdminExists)]
    [InlineData(BootstrapIgnoredReason.LockTimeout)]
    [Trait("AC", "FEAT-003/US-7/S4")]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public void BootstrapIgnored_Logged_HasEventId1506AndTheReason(BootstrapIgnoredReason reason)
    {
        _harness.Audit.BootstrapIgnored(_actor, "owner@gmail.com", reason);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1506);
        record.Level.ShouldBe(LogLevel.Information);
        record.Message.ShouldContain($"Reason={reason}");
        record.Message.ShouldNotContain("owner@gmail.com");
    }

    [Theory]
    [InlineData(UserLookupFilter.None)]
    [InlineData(UserLookupFilter.Email)]
    [InlineData(UserLookupFilter.Role)]
    [InlineData(UserLookupFilter.EmailAndRole)]
    [Trait("AC", "FEAT-003/US-10/S6")]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public void UserLookup_Logged_HasEventId1507TheFilterKindAndTheResultCountOnly(UserLookupFilter filter)
    {
        _harness.Audit.UserLookup(_actor, filter, resultCount: 7);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1507);
        record.Level.ShouldBe(LogLevel.Information);
        record.Message.ShouldContain($"FilterKind={filter}");
        record.Message.ShouldContain("ResultCount=7");
        record.Message.ShouldContain($"ActorId={_actor}");
        (record.StructuredState ?? []).Select(pair => pair.Key).ShouldNotContain("Email");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public void BootstrapConfigured_Logged_IsAnOperationalEvent2301WithTheMaskedEmailOnly()
    {
        _harness.Audit.BootstrapConfigured("owner@gmail.com");

        var record = _harness.Logs.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(2301);
        record.Category.ShouldBe(typeof(AuthAudit).FullName);
        record.Message.ShouldBe("Bootstrap admin email configured: o***@gmail.com");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S1")]
    public void RoleLockTimeout_Logged_IsAnOperationalWarning3502()
    {
        _harness.Audit.RoleLockTimeout(RoleOperation.Revoke);

        var record = _harness.Logs.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(3502);
        record.Level.ShouldBe(LogLevel.Warning);
        record.Category.ShouldBe(typeof(AuthAudit).FullName);
        record.Message.ShouldContain("Operation=Revoke");
    }

    // ---- never a secret, never a full email ----

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S2")]
    public void RoleEvents_NeverContainATokenAFullEmailOrAList()
    {
        _harness.Audit.RoleGranted(_actor, _target, Email, "Moderator");
        _harness.Audit.RoleRevoked(_actor, _target, Email, "Moderator", 1);
        _harness.Audit.RoleChangeRefused(RoleOperation.Grant, RoleRefusalReason.NotEligible, _actor, _target, Email, "Admin");
        _harness.Audit.RoleManagementDenied(RoleOperation.Revoke, _actor, _target, "Admin");
        _harness.Audit.BootstrapApplied(_actor, Email);
        _harness.Audit.BootstrapIgnored(_actor, Email, BootstrapIgnoredReason.AdminExists);
        _harness.Audit.UserLookup(_actor, UserLookupFilter.EmailAndRole, 20);

        _harness.AuditRecords.Count.ShouldBe(7);
        foreach (var record in _harness.AuditRecords)
        {
            var texts = new List<string> { record.Message };
            texts.AddRange((record.StructuredState ?? []).Select(pair => pair.Value ?? string.Empty));
            foreach (var text in texts)
            {
                text.ShouldNotContain("eyJ");
                text.ShouldNotContain(Email);
            }
        }
    }

    // ---- metrics ----

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public void RoleChanges_AreCountedByOperationAndResultWithoutAnyUserData()
    {
        var collector = _harness.Collect("auth.role_changes");

        _harness.Audit.RoleGranted(_actor, _target, Email, "Moderator");
        _harness.Audit.RoleRevoked(_actor, _target, Email, "Moderator", 0);
        _harness.Audit.RoleChangeNoOp(RoleOperation.Grant);
        _harness.Audit.RoleChangeRefused(RoleOperation.Revoke, RoleRefusalReason.LastAdmin, _actor, _target, Email, "Admin");
        _harness.Audit.RoleManagementDenied(RoleOperation.Grant, _actor, _target, null);

        var tags = collector.GetMeasurementSnapshot()
            .Select(measurement => (Operation: (string)measurement.Tags["operation"]!, Result: (string)measurement.Tags["result"]!, measurement.Tags.Count))
            .ToList();
        tags.ShouldBe(
        [
            ("grant", "applied", 2),
            ("revoke", "applied", 2),
            ("grant", "noop", 2),
            ("revoke", "refused", 2),
            ("grant", "denied", 2),
        ]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    [Trait("AC", "FEAT-003/US-7/S4")]
    public void Bootstrap_IsCountedAsAppliedOrIgnored()
    {
        var collector = _harness.Collect("auth.bootstrap_admin");

        _harness.Audit.BootstrapApplied(_actor, Email);
        _harness.Audit.BootstrapIgnored(_actor, Email, BootstrapIgnoredReason.AdminExists);

        collector.GetMeasurementSnapshot().Select(measurement => measurement.Tags["result"]).ShouldBe(["applied", "ignored"]);
    }

    // ---- an audit failure never changes an outcome ----

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S3")]
    public void AnyRoleAuditMethod_WhenTheAuditLoggerThrows_NeverThrowsReportsTheFailureAndCountsIt()
    {
        var factory = new BrokenAuditLoggerFactory();
        var audit = new AuthAudit(factory, _harness.ClientIpAccessor, new AuthMetrics(_harness.MeterFactory));
        var failures = _harness.Collect("auth.audit_failures");

        Should.NotThrow(() => audit.RoleGranted(_actor, _target, Email, "Moderator"));
        Should.NotThrow(() => audit.RoleRevoked(_actor, _target, Email, "Moderator", 1));
        Should.NotThrow(() => audit.RoleChangeRefused(RoleOperation.Grant, RoleRefusalReason.NotEligible, _actor, _target, Email, "Admin"));
        Should.NotThrow(() => audit.RoleManagementDenied(RoleOperation.Grant, _actor, _target, null));
        Should.NotThrow(() => audit.BootstrapApplied(_actor, Email));
        Should.NotThrow(() => audit.BootstrapIgnored(_actor, Email, BootstrapIgnoredReason.AdminExists));
        Should.NotThrow(() => audit.UserLookup(_actor, UserLookupFilter.None, 3));

        factory.Operational.Records.Select(record => record.EventId.Id).ShouldAllBe(id => id == 3901);
        factory.Operational.Records.Count.ShouldBe(7);
        factory.Operational.Records.Select(record => record.Message).ShouldAllBe(message => !message.Contains(Email) && !message.Contains("disk full"));
        factory.Operational.Records[0].Message.ShouldContain("AuditEventId=1501");
        factory.Operational.Records[6].Message.ShouldContain("AuditEventId=1507");
        failures.GetMeasurementSnapshot().Sum(measurement => measurement.Value).ShouldBe(7);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S3")]
    public void AnyRoleAuditMethod_WhenEvenTheOperationalLoggerThrows_StillNeverThrows()
    {
        var factory = new BrokenAuditLoggerFactory { OperationalThrows = true };
        var audit = new AuthAudit(factory, _harness.ClientIpAccessor, new AuthMetrics(_harness.MeterFactory));

        Should.NotThrow(() => audit.RoleGranted(_actor, _target, Email, "Moderator"));
        Should.NotThrow(() => audit.BootstrapConfigured(Email));
        Should.NotThrow(() => audit.RoleLockTimeout(RoleOperation.Grant));
    }
}
