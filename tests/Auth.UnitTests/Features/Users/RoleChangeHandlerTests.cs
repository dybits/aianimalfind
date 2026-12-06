using System.Security.Claims;
using Auth.Api.Features.Users;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Roles;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging;
using Moq;

namespace Auth.UnitTests.Features.Users;

/// <summary>
/// The grant and revoke handlers over a strict mock of the role management service: outcome to status and body, the role name
/// check with its audit entry, the actor taken from the token only, and the audit entries written after the result.
/// </summary>
public sealed class RoleChangeHandlerTests : IDisposable
{
    private static readonly Guid _target = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private readonly AuditHarness _harness = new();
    private readonly Mock<IRoleManagementService> _service = new(MockBehavior.Strict);
    private readonly GrantRoleHandler _grant;
    private readonly RevokeRoleHandler _revoke;

    public RoleChangeHandlerTests()
    {
        var processor = new RoleChangeProcessor(_service.Object, _harness.Audit);
        _grant = new GrantRoleHandler(processor);
        _revoke = new RevokeRoleHandler(processor);
    }

    public void Dispose() => _harness.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Guid ActorId => TestPrincipals.AdminId;

    private Task<Results<Ok<UserRolesResponse>, ValidationProblem, ProblemHttpResult>> GrantAsync(string? role, ClaimsPrincipal? caller = null) =>
        _grant.HandleAsync(caller ?? TestPrincipals.Admin(), _target, new GrantRoleRequest(role), Token);

    private Task<Results<Ok<UserRolesResponse>, ValidationProblem, ProblemHttpResult>> RevokeAsync(string? role, ClaimsPrincipal? caller = null) =>
        _revoke.HandleAsync(caller ?? TestPrincipals.Admin(), _target, role, Token);

    private static RoleChangeResult Applied(string email = "ben@gmail.com", int sessions = 0, params string[] roles) =>
        RoleChangeResult.Applied(email, sessions).WithRoles(roles);

    private IEnumerable<int> AuditIds => _harness.AuditRecords.Select(record => record.Id.Id);

    // ---- grant ----

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S1")]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public async Task Grant_Moderator_Returns200WithTheRolesLeastToMostPrivilegedAndAuditsGranted()
    {
        _service.Setup(service => service.GrantAsync(ActorId, _target, "Moderator", Token)).ReturnsAsync(Applied(roles: [RoleNames.Moderator, RoleNames.User]));

        var result = await GrantAsync("Moderator");

        var ok = result.Result.ShouldBeOfType<Ok<UserRolesResponse>>();
        ok.Value!.Id.ShouldBe(_target);
        ok.Value.Roles.ShouldBe(["User", "Moderator"]);
        AuditIds.ShouldBe([1501]);
        var record = _harness.AuditRecords.Single();
        record.Message.ShouldContain($"ActorId={ActorId}");
        record.Message.ShouldContain($"TargetId={_target}");
        record.Message.ShouldContain("Role=Moderator");
        record.Message.ShouldContain("b***@gmail.com");
        record.Message.ShouldNotContain("ben@gmail.com");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S2")]
    public async Task Grant_Admin_ReturnsAllThreeRolesInOrder()
    {
        _service.Setup(service => service.GrantAsync(ActorId, _target, "Admin", Token)).ReturnsAsync(Applied(roles: [RoleNames.Admin, RoleNames.User, RoleNames.Moderator]));

        var result = await GrantAsync("Admin");

        result.Result.ShouldBeOfType<Ok<UserRolesResponse>>().Value!.Roles.ShouldBe(["User", "Moderator", "Admin"]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S3")]
    public async Task Grant_RoleAlreadyHeld_Returns200WithoutAGrantedAuditEntryButCountsANoOp()
    {
        _service.Setup(service => service.GrantAsync(ActorId, _target, "Moderator", Token))
            .ReturnsAsync(RoleChangeResult.NoOp("ben@gmail.com").WithRoles([RoleNames.User, RoleNames.Moderator]));
        var collector = _harness.Collect("auth.role_changes");

        var result = await GrantAsync("Moderator");

        result.Result.ShouldBeOfType<Ok<UserRolesResponse>>().Value!.Roles.ShouldBe(["User", "Moderator"]);
        _harness.AuditRecords.ShouldBeEmpty();
        collector.GetMeasurementSnapshot().Single().Tags["result"].ShouldBe("noop");
    }

    [Theory]
    [InlineData("User")]
    [InlineData("SuperAdmin")]
    [InlineData("")]
    [InlineData("moderator")]
    [InlineData("ADMIN")]
    [InlineData(null)]
    [Trait("AC", "FEAT-003/US-5/S4")]
    public async Task Grant_RoleThatIsNotExactlyModeratorOrAdmin_Is400OnTheRoleFieldAndAuditedWithoutTheText(string? role)
    {
        var result = await GrantAsync(role);

        var problem = result.Result.ShouldBeOfType<ValidationProblem>();
        problem.StatusCode.ShouldBe(400);
        problem.ProblemDetails.Errors.ShouldContainKey("role");
        problem.ProblemDetails.Errors["role"].ShouldBe(["Role must be Moderator or Admin."]);
        _service.VerifyNoOtherCalls();
        AuditIds.ShouldBe([1503]);
        var record = _harness.AuditRecords.Single();
        record.Message.ShouldContain("Reason=InvalidRole");
        record.Message.ShouldContain("Operation=Grant");
        if (!string.IsNullOrEmpty(role))
        {
            record.Message.ShouldNotContain($"Role={role}");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S5")]
    public async Task Grant_UnknownUser_Is404UserNotFoundAndNothingIsAudited()
    {
        _service.Setup(service => service.GrantAsync(ActorId, _target, "Moderator", Token)).ReturnsAsync(RoleChangeResult.NotFound());

        var result = await GrantAsync("Moderator");

        var problem = result.Result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(404);
        problem.ProblemDetails.Detail.ShouldBe("User not found.");
        _harness.AuditRecords.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S6")]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public async Task Grant_ToAnAccountWithoutAProvenEmail_Is409AndTheRefusalIsAuditedWithTheEligibility()
    {
        _service.Setup(service => service.GrantAsync(ActorId, _target, "Moderator", Token)).ReturnsAsync(RoleChangeResult.NotEligible("ben@outlook.com", StaffEligibility.GoogleEmailNotAuthoritative));

        var result = await GrantAsync("Moderator");

        var problem = result.Result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Detail.ShouldBe("The user's email address is not proven: it must be verified with the link we sent, or come from a Google sign-in that Google vouches for.");
        AuditIds.ShouldBe([1503]);
        _harness.AuditRecords.Single().Message.ShouldContain("Reason=NotEligible");
        _harness.AuditRecords.Single().Message.ShouldContain("Eligibility=GoogleEmailNotAuthoritative");
    }

    [Fact]
    [Trait("AC", "FEAT-030/US-1/S3")]
    public async Task Grant_ToAnUnverifiedAccount_Is409AndAuditedAsRefusedNotGranted()
    {
        _service.Setup(service => service.GrantAsync(ActorId, _target, "Moderator", Token)).ReturnsAsync(RoleChangeResult.NotEligible("new@example.com", StaffEligibility.EmailNotVerified));

        var result = await GrantAsync("Moderator");

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(409);
        AuditIds.ShouldBe([1503]);
        _harness.AuditRecords.Single().Message.ShouldContain("Eligibility=EmailNotVerified");
        _harness.AuditRecords.Single().Message.ShouldNotContain("new@example.com");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S11")]
    [Trait("AC", "FEAT-003/US-11/S1")]
    [Trait("AC", "FEAT-030/US-1/S9")]
    public async Task Grant_CallerWhoLostAdminUnderTheLock_Is403AndTheDeniedCallIsAudited()
    {
        _service.Setup(service => service.GrantAsync(ActorId, _target, "Admin", Token)).ReturnsAsync(RoleChangeResult.Forbidden());

        var result = await GrantAsync("Admin");

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(403);
        AuditIds.ShouldBe([1504]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S1")]
    public async Task Grant_RoleLockTimeout_Is409TryAgainAndAuditedAsRefusedWithTheOperationalWarning()
    {
        _service.Setup(service => service.GrantAsync(ActorId, _target, "Moderator", Token)).ReturnsAsync(RoleChangeResult.LockTimeout());

        var result = await GrantAsync("Moderator");

        var problem = result.Result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Detail.ShouldBe("Another role change is in progress. Try again.");
        AuditIds.ShouldBe([1503]);
        _harness.Logs.GetSnapshot().Select(record => record.Id.Id).ShouldContain(3502);
    }

    // ---- revoke ----

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S1")]
    [Trait("AC", "FEAT-003/US-8/S2")]
    public async Task Revoke_Moderator_Returns200AndAuditsRevokedWithTheNumberOfEndedSessions()
    {
        _service.Setup(service => service.RevokeAsync(ActorId, _target, "Moderator", Token)).ReturnsAsync(Applied(sessions: 2, roles: [RoleNames.User]));

        var result = await RevokeAsync("Moderator");

        result.Result.ShouldBeOfType<Ok<UserRolesResponse>>().Value!.Roles.ShouldBe(["User"]);
        AuditIds.ShouldBe([1502]);
        _harness.AuditRecords.Single().Message.ShouldContain("SessionsRevoked=2");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S7")]
    public async Task Revoke_RoleNotHeld_Returns200WithoutARevokedAuditEntry()
    {
        _service.Setup(service => service.RevokeAsync(ActorId, _target, "Moderator", Token))
            .ReturnsAsync(RoleChangeResult.NoOp("ben@gmail.com").WithRoles([RoleNames.User]));

        var result = await RevokeAsync("Moderator");

        result.Result.ShouldBeOfType<Ok<UserRolesResponse>>().Value!.Roles.ShouldBe(["User"]);
        _harness.AuditRecords.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("User")]
    [InlineData("SuperAdmin")]
    [InlineData("moderator")]
    [InlineData("")]
    [InlineData(null)]
    [Trait("AC", "FEAT-003/US-6/S6")]
    public async Task Revoke_TheBaselineRoleOrAnUnknownRole_Is400AndTheRolesAreUnchanged(string? role)
    {
        var result = await RevokeAsync(role);

        result.Result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors.ShouldContainKey("role");
        _service.VerifyNoOtherCalls();
        AuditIds.ShouldBe([1503]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S4")]
    public async Task Revoke_TheLastAdmin_Is409WithTheDocumentedTextAndTheRefusalIsAudited()
    {
        _service.Setup(service => service.RevokeAsync(ActorId, ActorId, "Admin", Token)).ReturnsAsync(RoleChangeResult.LastAdmin("owner@gmail.com"));

        var result = await _revoke.HandleAsync(TestPrincipals.Admin(), ActorId, "Admin", Token);

        var problem = result.Result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Detail.ShouldBe("The last Admin cannot be removed.");
        AuditIds.ShouldBe([1503]);
        _harness.AuditRecords.Single().Message.ShouldContain("Reason=LastAdmin");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S8")]
    public async Task Revoke_UnknownUser_Is404()
    {
        _service.Setup(service => service.RevokeAsync(ActorId, _target, "Admin", Token)).ReturnsAsync(RoleChangeResult.NotFound());

        (await RevokeAsync("Admin")).Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S9")]
    public async Task Revoke_CallerWhoLostAdminUnderTheLock_Is403AndAudited()
    {
        _service.Setup(service => service.RevokeAsync(ActorId, _target, "Admin", Token)).ReturnsAsync(RoleChangeResult.Forbidden());

        (await RevokeAsync("Admin")).Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(403);
        AuditIds.ShouldBe([1504]);
    }

    // ---- the actor ----

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S7")]
    public async Task GrantAndRevoke_TheActorIsAlwaysTheSubjectOfTheToken_NoRequestMemberCanNameAnother()
    {
        typeof(GrantRoleRequest).GetProperties().Select(property => property.Name).ShouldBe(["Role"]);
        typeof(GrantRoleHandler).GetMethod(nameof(GrantRoleHandler.HandleAsync))!.GetParameters().Select(parameter => parameter.ParameterType)
            .ShouldBe([typeof(ClaimsPrincipal), typeof(Guid), typeof(GrantRoleRequest), typeof(CancellationToken)]);

        _service.Setup(service => service.GrantAsync(TestPrincipals.AnnaId, _target, "Moderator", Token)).ReturnsAsync(RoleChangeResult.Forbidden());

        await GrantAsync("Moderator", TestPrincipals.User());

        _service.Verify(service => service.GrantAsync(TestPrincipals.AnnaId, _target, "Moderator", Token), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S8")]
    public async Task Grant_UserGrantingAdminToThemselves_IsRefusedWith403AndAudited()
    {
        // Defence in depth: the policy refuses this caller first; if a request ever got here the service says Forbidden.
        _service.Setup(service => service.GrantAsync(TestPrincipals.AnnaId, TestPrincipals.AnnaId, "Admin", Token)).ReturnsAsync(RoleChangeResult.Forbidden());

        var result = await _grant.HandleAsync(TestPrincipals.User(), TestPrincipals.AnnaId, new GrantRoleRequest("Admin"), Token);

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(403);
        AuditIds.ShouldBe([1504]);
        _harness.AuditRecords.Single().Message.ShouldContain($"ActorId={TestPrincipals.AnnaId}");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S7")]
    public async Task GrantAndRevoke_TokenWithoutAValidSubject_Is403AndNothingReachesTheService()
    {
        var grant = await GrantAsync("Moderator", TestPrincipals.WithoutSubject());
        var revoke = await RevokeAsync("Moderator", TestPrincipals.WithoutSubject());

        grant.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(403);
        revoke.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(403);
        _service.VerifyNoOtherCalls();
        AuditIds.ShouldBe([1504, 1504]);
    }

    // ---- an audit failure never changes the outcome ----

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S3")]
    public async Task Grant_WhenTheAuditLoggerThrows_StillReturns200TheRoleStaysAndTheFailureIsReported()
    {
        var factory = new BrokenAuditLoggerFactory();
        var audit = new AuthAudit(factory, _harness.ClientIpAccessor, new AuthMetrics(_harness.MeterFactory));
        var handler = new GrantRoleHandler(new RoleChangeProcessor(_service.Object, audit));
        _service.Setup(service => service.GrantAsync(ActorId, _target, "Moderator", Token)).ReturnsAsync(Applied(roles: [RoleNames.User, RoleNames.Moderator]));
        var failures = _harness.Collect("auth.audit_failures");

        var result = await handler.HandleAsync(TestPrincipals.Admin(), _target, new GrantRoleRequest("Moderator"), Token);

        result.Result.ShouldBeOfType<Ok<UserRolesResponse>>().Value!.Roles.ShouldBe(["User", "Moderator"]);
        _service.Verify(service => service.GrantAsync(ActorId, _target, "Moderator", Token), Times.Once);
        factory.Operational.Records.Select(record => record.EventId.Id).ShouldBe([3901]);
        factory.Operational.Records[0].Level.ShouldBe(LogLevel.Error);
        failures.GetMeasurementSnapshot().Sum(measurement => measurement.Value).ShouldBe(1);
    }
}
