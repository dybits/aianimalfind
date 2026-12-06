using System.Text.Json;
using Auth.Api.Features.Users;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Roles;
using Auth.UnitTests.TestSupport;

namespace Auth.UnitTests.Qa;

/// <summary>QA edge cases for FEAT-030 (ADR-0041): wire format, audit field boundaries, no leak of the old field.</summary>
public sealed class StaffEligibilityQaTests : IDisposable
{
    private static readonly Guid _actor = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid _target = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private const string Email = "pavel@example.com";
    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);

    private readonly AuditHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Theory]
    [Trait("AC", "FEAT-030/US-2/S1")]
    [InlineData(StaffEligibility.Eligible, "Eligible")]
    [InlineData(StaffEligibility.EmailNotVerified, "EmailNotVerified")]
    [InlineData(StaffEligibility.GoogleEmailNotAuthoritative, "GoogleEmailNotAuthoritative")]
    public void UserSummaryResponse_Serialises_StaffEligibilityAsAStringAndHasNoOldField(StaffEligibility value, string expected)
    {
        var item = new UserSummaryResponse(_target, Email, ["User"], value, ["password"], DateTimeOffset.UnixEpoch);

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(item, _web));

        json.RootElement.GetProperty("staffEligibility").GetString().ShouldBe(expected);
        json.RootElement.TryGetProperty("emailProvenByGoogle", out _).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-030/NFR-Audit")]
    public void RoleChangeRefused_NotEligibleWithoutAnEligibility_WritesADash()
    {
        _harness.Audit.RoleChangeRefused(RoleOperation.Grant, RoleRefusalReason.NotEligible, _actor, _target, Email, "Moderator");

        _harness.AuditRecords.ShouldHaveSingleItem().Message.ShouldContain("Eligibility=-");
    }

    [Theory]
    [Trait("AC", "FEAT-030/NFR-Audit")]
    [InlineData(RoleRefusalReason.LastAdmin)]
    [InlineData(RoleRefusalReason.InvalidRole)]
    public void RoleChangeRefused_OtherReasonsNeverCarryAnEligibility_EvenWhenOneIsPassed(RoleRefusalReason reason)
    {
        _harness.Audit.RoleChangeRefused(RoleOperation.Revoke, reason, _actor, _target, Email, "Admin", StaffEligibility.EmailNotVerified);

        _harness.AuditRecords.ShouldHaveSingleItem().Message.ShouldContain("Eligibility=-");
    }

    [Fact]
    [Trait("AC", "FEAT-030/US-1/S3")]
    public void Rule_DoesNotDependOnTheAuthorityFlagWithoutAGoogleLogin()
    {
        // A password account with a stale authority flag stays decided by the confirmation only.
        StaffEligibilityRule.Evaluate(false, false, true).ShouldBe(StaffEligibility.EmailNotVerified);
        StaffEligibilityRule.Evaluate(true, false, false).ShouldBe(StaffEligibility.Eligible);
    }
}
